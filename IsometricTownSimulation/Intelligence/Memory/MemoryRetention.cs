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

    internal void Remember(double now, string kind, string text, int? other, string? eventId, double salience,
        DecisionMemory? decision = null)
    {
        Entries.Add(new(now, kind, text, other, eventId, Math.Clamp(salience, 0, 1), decision));
        if (Entries.Count > EntryLimit) Entries.RemoveAt(0);
    }

    /// <summary>Retains the selected choice even when it falls outside the most probable alternatives.</summary>
    internal void RememberDecision(double now, ChoiceEstimate choice, List<ChoiceEstimate> choices,
        string reason, string? eventId)
    {
        var candidates = choices.OrderByDescending(c => c.Probability).Take(CandidateLimit).ToList();
        if (candidates.All(c => c.AffordanceId != choice.AffordanceId)) candidates[^1] = choice;
        while (Entries.Count(e => e.Kind == "decision") >= DecisionLimit)
            Entries.RemoveAt(Entries.FindIndex(e => e.Kind == "decision"));
        Remember(now, "decision", reason, null, eventId, .7,
            new(choice.AffordanceId, choice.Activity, choice.Utility, choice.Probability,
                $"{reason} {choice.Reason}", candidates.AsReadOnly()));
    }

    /// <summary>Estimates familiarity from up to eight completed visits recorded in the activity history.</summary>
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
