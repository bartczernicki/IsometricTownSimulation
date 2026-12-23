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

    internal void Add(DecisionRecord record)
    {
        if (records.Count == Limit) records.RemoveAt(0);
        records.Add(record);
    }

    internal void Close(double now, DecisionOutcome outcome, string reason)
    {
        if (Pending is { } record)
            records[^1] = record with { Outcome = outcome, OutcomeTime = now, OutcomeReason = reason };
    }

    internal List<DecisionRecord>? Save() => records.Count == 0 ? null : [.. records];

    internal void Load(List<DecisionRecord>? saved)
    {
        records.Clear();
        if (saved is not null) records.AddRange(saved);
    }

    internal IReadOnlyList<DecisionRecord> Read(IEnumerable<DecisionRecord> sampled, CommitmentStatus? status)
    {
        var latest = records.Concat(sampled).OrderByDescending(d => d.DecisionId).Take(Limit).ToArray();
        if (latest is [{ Outcome: DecisionOutcome.Pending } active, ..])
            latest[0] = active with { Commitment = status };
        return Array.AsReadOnly(latest);
    }
}
