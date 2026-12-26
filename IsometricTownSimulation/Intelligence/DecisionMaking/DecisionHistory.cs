namespace IsometricTownSimulation.Intelligence.DecisionMaking;

/// <summary>
/// Holds rules and decisions within routines separately from learned experiences. Merges them with
/// sampled choices by simulation-wide ID only when someone reads the history.
/// </summary>
internal sealed class DecisionHistory
{
    internal const int Limit = 16;
    private readonly List<DecisionRecord> records = [];

    // A completed routine choice can follow a still-active duty or conversation.
    // Its owner must survive even if a long shift outlasts the visible history.
    internal DecisionRecord? Pending { get; private set; }

    /// <summary>Appends a rule-based decision, evicting the oldest entry when the history is full.</summary>
    /// <param name="record">Decision to store in chronological order.</param>
    internal void Add(DecisionRecord record)
    {
        if (records.Count == Limit) records.RemoveAt(0);
        records.Add(record);
        if (record.Outcome == DecisionOutcome.Pending) Pending = record;
    }

    /// <summary>
    /// Records the outcome of the latest pending decision, leaving completed decisions unchanged.
    /// </summary>
    /// <param name="now">Elapsed simulation seconds at the end of the decision.</param>
    /// <param name="outcome">Result of the resident’s commitment.</param>
    /// <param name="reason">Explanation retained alongside the outcome in the inspector.</param>
    internal void Close(double now, DecisionOutcome outcome, string reason)
    {
        if (Pending is not { } record) return;
        Pending = null;
        for (var i = records.Count - 1; i >= 0; i--)
            if (ReferenceEquals(records[i], record))
            {
                records[i] = record with { Outcome = outcome, OutcomeTime = now, OutcomeReason = reason };
                break;
            }
    }

    internal EligibilityTrace? EligibilityFor(long id) => records.FirstOrDefault(d => d.DecisionId == id)?.Eligibility;

    internal List<DecisionRecord>? Save()
    {
        if (records.Count == 0) return null;
        return Pending is { } active && active.DecisionId < records[0].DecisionId
            ? [active, .. records] : [.. records];
    }

    internal void Load(List<DecisionRecord>? saved)
    {
        records.Clear();
        Pending = saved?.FirstOrDefault(d => d.Outcome == DecisionOutcome.Pending);
        if (saved is not null) records.AddRange(saved.TakeLast(Limit));
    }

    /// <summary>
    /// Merges rule-based and sampled decisions and attaches live progress to a pending commitment.
    /// </summary>
    /// <param name="sampled">Retained sampled decisions, newest first.</param>
    /// <param name="describe">Builds a full trace only for a sample that will actually be shown.</param>
    /// <param name="status">Live progress to attach to the active decision, when visible.</param>
    /// <param name="limit">Number of steps requested by the compact or expanded graph.</param>
    /// <returns>Up to 16 decisions in descending town-wide ID order.</returns>
    internal IReadOnlyList<DecisionRecord> Read(IEnumerable<MemoryEntry> sampled, Func<MemoryEntry, DecisionRecord> describe,
        CommitmentStatus? status, int limit = Limit)
    {
        var latest = new List<DecisionRecord>(limit);
        using var draws = sampled.GetEnumerator();
        var hasDraw = draws.MoveNext();
        var index = records.Count - 1;
        while (latest.Count < limit && (index >= 0 || hasDraw))
        {
            var takeDraw = hasDraw && (index < 0 || draws.Current.Decision!.Evidence!.DecisionId > records[index].DecisionId);
            var next = takeDraw ? describe(draws.Current) : records[index--];
            latest.Add(next.Outcome == DecisionOutcome.Pending ? next with { Commitment = status } : next);
            if (takeDraw) hasDraw = draws.MoveNext();
        }
        return latest.AsReadOnly();
    }
}
