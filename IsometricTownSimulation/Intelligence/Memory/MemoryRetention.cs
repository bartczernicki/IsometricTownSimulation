using IsometricTownSimulation.Intelligence.DecisionMaking;

namespace IsometricTownSimulation.Intelligence.Memory;

/// <summary>
/// Holds one resident's remembered experiences, known events and discovered destinations.
/// Keeps recent decisions available for inspection as older experiences lose salience.
/// </summary>
internal sealed class MemoryRetention
{
    internal const int EntryLimit = 64;
    internal const int DecisionLimit = 16;
    internal const int CandidateLimit = 12;

    internal List<MemoryEntry> Entries { get; } = [];
    internal Dictionary<string, KnownInformation> Information { get; } = [];
    internal Discoveries Discovered { get; } = new();
    // Keep evidence reachable if a rush of news evicts a pending decision from the
    // behavioral history. Pinning a slot in Entries would change future familiarity.
    private MemoryEntry? tracked;
    internal long? ActiveDecisionId => tracked?.Decision?.Evidence is { Outcome: DecisionOutcome.Pending } e ? e.DecisionId : null;
    internal DecisionPriority? ActivePriority =>
        tracked?.Decision?.Evidence is { Outcome: DecisionOutcome.Pending } e ? e.Priority : null;
    internal MemoryEntry? RetainedDecision => tracked is { } saved &&
        !Entries.Any(e => ReferenceEquals(e.Decision, saved.Decision)) ? saved : null;

    /// <summary>
    /// Enumerates recorded draws, including the separately retained sample if the original episode has been
    /// evicted.
    /// </summary>
    /// <returns>Episodes with sampling evidence, newest first.</returns>
    internal IEnumerable<MemoryEntry> SampledDecisions()
    {
        if (RetainedDecision is { } retained) yield return retained;
        for (var i = Entries.Count - 1; i >= 0; i--)
            if (Entries[i].Decision?.Evidence is not null) yield return Entries[i];
    }

    /// <summary>Appends an episode and evicts the oldest entry if the memory limit is exceeded.</summary>
    /// <param name="now">Current elapsed simulation time in seconds.</param>
    /// <param name="kind">Episode category used for recall.</param>
    /// <param name="text">Description to retain.</param>
    /// <param name="other">ID of the other resident, if involved.</param>
    /// <param name="eventId">ID of the related event, if any.</param>
    /// <param name="salience">Initial strength of the memory, clamped to [0, 1].</param>
    /// <param name="decision">Optional historical evidence for an activity choice.</param>
    internal void Remember(double now, string kind, string text, int? other, string? eventId, double salience,
        DecisionMemory? decision = null)
    {
        Entries.Add(new(now, kind, text, other, eventId, Math.Clamp(salience, 0, 1), decision));
        if (Entries.Count > EntryLimit) Entries.RemoveAt(0);
    }

    /// <summary>Retains the selected choice even when it falls outside the most probable alternatives.</summary>
    /// <param name="now">Current elapsed simulation time in seconds.</param>
    /// <param name="id">Town-wide ID assigned to this decision.</param>
    /// <param name="source">Whether this draw began a free choice or replaced an earlier plan.</param>
    /// <param name="temperature">Softmax temperature used for this selection.</param>
    /// <param name="sample">Selected candidate, random draw and winning interval.</param>
    /// <param name="choices">All candidates scored for this draw, including any later omitted from history.</param>
    /// <param name="reason">Explanation recorded with the selection.</param>
    /// <param name="eventId">ID of the incident behind the choice, if any.</param>
    /// <param name="interruptedId">ID of the displaced decision, if any.</param>
    /// <param name="priority">Protection against later interruptions, determined at acceptance.</param>
    internal void RememberDecision(double now, long id, DecisionSource source, double temperature,
        SampledChoice sample, List<ChoiceEstimate> choices, string reason, string? eventId, long? interruptedId = null,
        DecisionPriority? priority = null)
    {
        var choice = sample.Choice;
        var ranked = choices.OrderByDescending(c => c.Probability).ToArray();
        var candidates = ranked.Length <= CandidateLimit ? ranked : ranked[..CandidateLimit];
        var other = 0d;
        for (var i = CandidateLimit; i < ranked.Length; i++)
        {
            // If the winner came from the tail, group the displaced twelfth choice
            // with the omitted alternatives. Sum even very small probabilities directly.
            if (ranked[i].AffordanceId == choice.AffordanceId)
            {
                other += candidates[^1].Probability;
                candidates[^1] = choice;
            }
            else other += ranked[i].Probability;
        }
        while (Entries.Count(e => e.Kind == "decision") >= DecisionLimit)
            Entries.RemoveAt(Entries.FindIndex(e => e.Kind == "decision"));
        Remember(now, "decision", reason, null, eventId, .7,
            new(choice.AffordanceId, choice.Activity, choice.Utility, choice.Probability,
                $"{reason} {choice.Reason}", Array.AsReadOnly(candidates))
            {
                Evidence = new(id, source, choices.Count, temperature, sample.RandomDraw,
                    sample.IntervalStart, sample.IntervalEnd, other, InterruptedDecisionId: interruptedId, Priority: priority)
            });
        tracked = Entries[^1];
    }

    /// <summary>Closes the original episode without changing its age or evicting another memory.</summary>
    /// <param name="now">Current elapsed simulation time in seconds.</param>
    /// <param name="outcome">Final status of the commitment.</param>
    /// <param name="reason">Explanation retained with the outcome.</param>
    internal void EndDecision(double now, DecisionOutcome outcome, string reason)
    {
        if (tracked?.Decision is not { Evidence: { Outcome: DecisionOutcome.Pending } evidence } decision) return;
        var result = evidence with { Outcome = outcome, OutcomeTime = now, OutcomeReason = reason };
        var updated = decision with { Evidence = result };
        for (var i = Entries.Count - 1; i >= 0; i--)
        {
            var entry = Entries[i];
            if (entry.Decision?.Evidence?.DecisionId != evidence.DecisionId) continue;
            Entries[i] = entry with { Decision = updated };
            tracked = null;
            return;
        }
        tracked = tracked with { Decision = updated };
    }

    /// <summary>Reconnects the sole pending decision to the saved goal after validation and migration.</summary>
    /// <param name="now">Current elapsed simulation time in seconds.</param>
    /// <param name="goalId">Restored destination key, if the resident still has a goal.</param>
    /// <param name="retained">Sample kept separately when its original episode fell out of memory.</param>
    internal void RestoreDecision(double now, string? goalId, MemoryEntry? retained)
    {
        tracked = retained ?? Entries.LastOrDefault(e => e.Decision?.Evidence?.Outcome == DecisionOutcome.Pending);
        if (ActiveDecisionId.HasValue && tracked!.Decision!.SelectedAffordanceId != goalId)
            EndDecision(now, DecisionOutcome.Abandoned, "The saved destination is no longer available.");
    }

    /// <summary>Estimates familiarity from up to eight completed visits recorded in the activity history.</summary>
    /// <param name="siteId">Destination key to match in remembered activity descriptions.</param>
    /// <returns>Recorded visits divided by eight, capped at one.</returns>
    internal double Familiarity(string siteId)
    {
        // Version 2 stores the destination in the episode text. Keep the original match
        // rule so existing histories produce the same activity probabilities.
        var visits = 0;
        foreach (var memory in Entries)
            if (memory.Kind == "activity" && memory.Text.Contains(siteId, StringComparison.Ordinal) && ++visits == 8)
                break;
        return visits / 8d;
    }

    /// <summary>
    /// Reduces episode salience and removes memories that are too old or too weak to recall.
    /// </summary>
    /// <param name="now">Current elapsed simulation time in seconds.</param>
    /// <param name="delta">Simulation seconds since this resident's last memory update.</param>
    internal void Decay(double now, double delta)
    {
        var retention = Math.Exp(-delta / 600);
        // Salience decays since the previous update. The cutoff also depends on
        // each episode's age. Compact in order without allocating a second list.
        var kept = 0;
        for (var i = 0; i < Entries.Count; i++)
        {
            var entry = Entries[i];
            var age = now - entry.At;
            var salience = entry.Salience * retention;
            if (age > 1800 || salience * Math.Exp(-age / 600) < .04) continue;
            Entries[kept++] = entry with { Salience = salience };
        }
        Entries.RemoveRange(kept, Entries.Count - kept);
    }
}
