namespace IsometricTownSimulation.Intelligence.DecisionMaking;

/// <summary>
/// Holds rule-based decisions separately from learned experiences. Merges them with
/// sampled choices by simulation-wide ID only when someone reads the history.
/// </summary>
internal sealed class DecisionHistory
{
    internal const int Limit = 16;
    private readonly List<DecisionRecord> records = [];

    internal DecisionRecord? Pending => records is [.., { Outcome: DecisionOutcome.Pending } current] ? current : null;

    /// <summary>Appends a rule-based decision, evicting the oldest entry when the history is full.</summary>
    /// <param name="record">Decision to store in chronological order.</param>
    internal void Add(DecisionRecord record)
    {
        if (records.Count == Limit) records.RemoveAt(0);
        records.Add(record);
    }

    /// <summary>
    /// Records the outcome of the latest pending decision, leaving completed decisions unchanged.
    /// </summary>
    /// <param name="now">Elapsed simulation seconds at the end of the decision.</param>
    /// <param name="outcome">Result of the resident’s commitment.</param>
    /// <param name="reason">Explanation retained alongside the outcome in the inspector.</param>
    internal void Close(double now, DecisionOutcome outcome, string reason)
    {
        if (Pending is { } record)
            records[^1] = record with { Outcome = outcome, OutcomeTime = now, OutcomeReason = reason };
    }

    internal EligibilityTrace? EligibilityFor(long id) => records.FirstOrDefault(d => d.DecisionId == id)?.Eligibility;

    internal List<DecisionRecord>? Save() => records.Count == 0 ? null : [.. records];

    internal void Load(List<DecisionRecord>? saved)
    {
        records.Clear();
        if (saved is not null) records.AddRange(saved);
    }

    /// <summary>
    /// Merges rule-based and sampled decisions and attaches live progress to a pending commitment.
    /// </summary>
    /// <param name="sampled">Sampled decisions retained in this resident's memory.</param>
    /// <param name="status">Live progress to attach to the newest decision if it is active.</param>
    /// <returns>Up to 16 decisions in descending town-wide ID order.</returns>
    internal IReadOnlyList<DecisionRecord> Read(IEnumerable<DecisionRecord> sampled, CommitmentStatus? status)
    {
        var latest = records.Concat(sampled).OrderByDescending(d => d.DecisionId).Take(Limit).ToArray();
        if (latest is [{ Outcome: DecisionOutcome.Pending } active, ..])
            latest[0] = active with { Commitment = status };
        return Array.AsReadOnly(latest);
    }
}
