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

    // Episodes are immutable. Only their salience changes on each memory update.
    // Keep both together so expiry and eviction never separate them.
    private readonly List<(MemoryEntry Episode, double Salience)> entries = [];
    internal int Count => entries.Count;

    internal Dictionary<string, KnownInformation> Information { get; } = [];
    internal Discoveries Discovered { get; } = new();
    // Keep evidence reachable if a rush of news evicts a pending decision from the
    // behavioral history. Pinning a slot in entries would change future familiarity.
    private MemoryEntry? tracked;
    internal long? ActiveDecisionId => tracked?.Decision?.Evidence is { Outcome: DecisionOutcome.Pending } e ? e.DecisionId : null;
    internal DecisionPriority? ActivePriority =>
        tracked?.Decision?.Evidence is { Outcome: DecisionOutcome.Pending } e ? e.Priority : null;
    internal MemoryEntry? RetainedDecision => tracked is { } saved &&
        !entries.Any(e => ReferenceEquals(e.Episode.Decision, saved.Decision)) ? saved : null;

    /// <summary>Reads the recorded event details. Use <see cref="Snapshot"/> for current salience.</summary>
    internal MemoryEntry EpisodeAt(int index) => entries[index].Episode;

    /// <summary>Captures the current history for the inspector or a saved town.</summary>
    internal List<MemoryEntry> Snapshot()
    {
        var result = new List<MemoryEntry>(Count);
        foreach (var (episode, salience) in entries)
            result.Add(episode.Salience == salience ? episode : episode with { Salience = salience });
        return result;
    }

    /// <summary>Resumes decay from the saved salience of each episode, in its original order.</summary>
    internal void RestoreEntries(IEnumerable<MemoryEntry> saved)
    {
        entries.Clear();
        foreach (var entry in saved) entries.Add((entry, entry.Salience));
    }

    /// <summary>
    /// Enumerates recorded draws, including the separately retained sample if the original episode has been
    /// evicted.
    /// </summary>
    /// <returns>Episodes with sampling evidence, newest first.</returns>
    internal IEnumerable<MemoryEntry> SampledDecisions()
    {
        if (RetainedDecision is { } retained) yield return retained;
        for (var i = entries.Count - 1; i >= 0; i--)
            if (entries[i].Episode.Decision?.Evidence is not null) yield return entries[i].Episode;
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
        var entry = new MemoryEntry(now, kind, text, other, eventId, Math.Clamp(salience, 0, 1), decision);
        entries.Add((entry, entry.Salience));
        if (entries.Count > EntryLimit) entries.RemoveAt(0);
    }

    /// <summary>Retains the selected choice even when it falls outside the most probable alternatives.</summary>
    /// <param name="now">Current elapsed simulation time in seconds.</param>
    /// <param name="id">Town-wide ID assigned to this decision.</param>
    /// <param name="source">Whether this draw began a free choice or replaced an earlier plan.</param>
    /// <param name="temperature">Softmax temperature used for this selection.</param>
    /// <param name="sample">Selected candidate, random draw and winning interval.</param>
    /// <param name="choices">All candidates in the same ranked order used by ActivitySelection.Select.</param>
    /// <param name="reason">Explanation recorded with the selection.</param>
    /// <param name="eventId">ID of the incident behind the choice, if any.</param>
    /// <param name="interruptedId">ID of the displaced decision, if any.</param>
    /// <param name="priority">Protection against later interruptions, determined at acceptance.</param>
    /// <param name="eligibility">Recorded conditions before scoring, when available.</param>
    internal void RememberDecision(double now, long id, DecisionSource source, double temperature,
        SampledChoice sample, List<ChoiceEstimate> choices, string reason, string? eventId, long? interruptedId = null,
        DecisionPriority? priority = null, EligibilityTrace? eligibility = null)
    {
        var choice = sample.Choice;
        var candidates = new ChoiceEstimate[Math.Min(choices.Count, CandidateLimit)];
        choices.CopyTo(0, candidates, 0, candidates.Length);
        var other = 0d;
        if (sample.DrawRank > CandidateLimit)
        {
            other = candidates[^1].Probability;
            candidates[^1] = choice;
        }
        // Sum the omitted mass directly, including values too small to survive 1 - retained.
        for (var i = CandidateLimit; i < choices.Count; i++)
            if (i + 1 != sample.DrawRank) other += choices[i].Probability;
        while (entries.Count(e => e.Episode.Kind == "decision") >= DecisionLimit)
            entries.RemoveAt(entries.FindIndex(e => e.Episode.Kind == "decision"));
        Remember(now, "decision", reason, null, eventId, .7,
            new(choice.AffordanceId, choice.Activity, choice.Utility, choice.Probability,
                $"{reason} {choice.Reason}", Array.AsReadOnly(candidates))
            {
                Evidence = new(id, source, choices.Count, temperature, sample.RandomDraw,
                    sample.IntervalStart, sample.IntervalEnd, other, InterruptedDecisionId: interruptedId, Priority: priority)
                    { DrawRank = sample.DrawRank, HasEligibility = eligibility is not null, Eligibility = eligibility }
            });
        tracked = entries[^1].Episode;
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
        for (var i = entries.Count - 1; i >= 0; i--)
        {
            var (entry, salience) = entries[i];
            if (entry.Decision?.Evidence?.DecisionId != evidence.DecisionId) continue;
            entries[i] = (entry with { Decision = updated }, salience);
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
        tracked = retained ?? entries.LastOrDefault(e => e.Episode.Decision?.Evidence?.Outcome == DecisionOutcome.Pending).Episode;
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
        foreach (var (memory, _) in entries)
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
        // each episode's age. Compact in order and reuse the unchanged episode.
        var kept = 0;
        for (var i = 0; i < entries.Count; i++)
        {
            var (entry, salience) = entries[i];
            var age = now - entry.At;
            salience *= retention;
            if (age > 1800 || salience * Math.Exp(-age / 600) < .04) continue;
            entries[kept++] = (entry, salience);
        }
        entries.RemoveRange(kept, entries.Count - kept);
    }
}
