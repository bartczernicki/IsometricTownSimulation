namespace IsometricTownSimulation.Intelligence.DecisionMaking;

/// <summary>
/// The resident's recorded plans in chronological order. An empty replacement between
/// two steps means only that one followed the other. Forecasts never enter this history.
/// </summary>
public sealed record DecisionTimeline(IReadOnlyList<DecisionRecord> Steps,
    IReadOnlyList<DecisionTransition?> Replacements, bool EarlierUnavailable)
{
    /// <summary>Orders one resident's retained records and checks explicit changes of plan.</summary>
    /// <param name="history">Decision records from one snapshot. The first record identifies the resident.</param>
    /// <returns>Ordered commitments with a transition only where adjacent steps form a verified replacement.</returns>
    public static DecisionTimeline Build(IReadOnlyList<DecisionRecord> history)
    {
        if (history.Count == 0) return new([], [], false);
        var steps = history.Where(d => d.ResidentId == history[0].ResidentId &&
                d.DecisionType != DecisionType.ContinuedCommitment)
            .OrderBy(d => d.DecisionId).ToArray();
        var changes = new DecisionTransition?[Math.Max(0, steps.Length - 1)];
        for (var i = 1; i < steps.Length; i++)
        {
            if (steps[i].InterruptedDecisionId != steps[i - 1].DecisionId) continue;
            // Reuse the strict chain validation, including truncated or ambiguous links.
            var journey = DecisionJourney.Build(history, steps[i].DecisionId);
            var index = 0;
            while (index < journey.Steps.Count && journey.Steps[index].DecisionId != steps[i].DecisionId) index++;
            if (index > 0 && index < journey.Steps.Count) changes[i - 1] = journey.Transitions[index - 1];
        }
        return new(steps, changes, steps.FirstOrDefault()?.InterruptedDecisionId.HasValue == true);
    }
}
