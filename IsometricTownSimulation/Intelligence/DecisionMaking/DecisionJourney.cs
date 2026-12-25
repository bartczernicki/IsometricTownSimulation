namespace IsometricTownSimulation.Intelligence.DecisionMaking;

/// <summary>
/// A resident's explicitly linked plans in chronological order. All lookups are local
/// to one captured history, since other towns can reuse both resident and decision IDs.
/// </summary>
public sealed record DecisionJourney(IReadOnlyList<DecisionRecord> Steps,
    IReadOnlyList<DecisionTransition> Transitions, bool EarlierUnavailable)
{
    /// <summary>
    /// Follows replacements in both directions. Missing or ambiguous links end the path.
    /// An unavailable or ambiguous selection returns an empty path.
    /// </summary>
    /// <param name="history">Captured history containing the selection and its potential replacements.</param>
    /// <param name="selectedId">Decision ID from which to follow the links.</param>
    /// <returns>The linked plans and transitions in chronological order, including any missing predecessor flag.</returns>
    public static DecisionJourney Build(IReadOnlyList<DecisionRecord> history, long selectedId)
    {
        var byId = new Dictionary<long, DecisionRecord?>();
        var replacements = new Dictionary<long, DecisionRecord?>();
        foreach (var record in history)
        {
            // Leave ambiguous keys in the index so a third occurrence cannot restore them.
            if (!byId.TryAdd(record.DecisionId, record)) byId[record.DecisionId] = null;
            if (record.InterruptedDecisionId is long prior && !replacements.TryAdd(prior, record))
                replacements[prior] = null;
        }

        if (selectedId <= 0 || byId.GetValueOrDefault(selectedId) is not { } selected)
            return new([], [], false);

        var steps = new List<DecisionRecord> { selected };
        while (steps[^1].InterruptedDecisionId is long prior && byId.GetValueOrDefault(prior) is { } previous &&
            replacements.GetValueOrDefault(prior) is not null && Replaced(previous, steps[^1]))
            steps.Add(previous);
        steps.Reverse();
        while (replacements.GetValueOrDefault(steps[^1].DecisionId) is { } next &&
            byId.GetValueOrDefault(next.DecisionId) is not null && Replaced(steps[^1], next))
            steps.Add(next);

        var transitions = steps.Zip(steps.Skip(1), Transition).ToArray();
        return new(steps.AsReadOnly(), Array.AsReadOnly(transitions), steps[0].InterruptedDecisionId.HasValue);
    }

    /// <summary>
    /// Validates an explicit replacement link. Increasing decision IDs prevent cycles even when
    /// several decisions share the same simulation time.
    /// </summary>
    /// <param name="prior">Earlier plan that was interrupted or abandoned.</param>
    /// <param name="next">Proposed replacement from the captured history.</param>
    /// <returns>True if the resident, outcome, decision types, and timestamps allow the replacement.</returns>
    private static bool Replaced(DecisionRecord prior, DecisionRecord next) =>
        prior.ResidentId == next.ResidentId && prior.DecisionId > 0 && next.DecisionId > prior.DecisionId &&
        prior.Outcome is DecisionOutcome.Abandoned or DecisionOutcome.Interrupted &&
        prior.DecisionType != DecisionType.ContinuedCommitment && next.DecisionType != DecisionType.ContinuedCommitment &&
        prior.SimulationTime >= 0 && next.SimulationTime >= prior.SimulationTime && double.IsFinite(next.SimulationTime) &&
        (prior.OutcomeTime is not double end || (end >= prior.SimulationTime && end <= next.SimulationTime));

    /// <summary>
    /// Explains how a new commitment displaced the previous plan and whether the earlier destination remained
    /// an option.
    /// </summary>
    /// <param name="prior">Displaced decision in a validated replacement chain.</param>
    /// <param name="next">Decision that replaced it.</param>
    /// <returns>Time between decisions, cause of the change and any evidence about the prior destination.</returns>
    private static DecisionTransition Transition(DecisionRecord prior, DecisionRecord next)
    {
        var oldId = prior.ProbabilisticTrace?.SelectedAffordanceId;
        var draw = next.ProbabilisticTrace;
        var chance = oldId is null ? null : draw?.Candidates.FirstOrDefault(c => c.AffordanceId == oldId)?.Probability;
        var reason = draw?.DecisionSource == DecisionSource.Replanning &&
            next.Trigger.Explanation == DecisionTrigger.ReplanningExplanation
            ? "Once the minimum commitment expired, a stronger option prompted a fresh draw."
            : next.Trigger.Explanation;
        return new(next.SimulationTime - prior.SimulationTime, reason, chance,
            oldId is not null && draw?.SelectedAffordanceId == oldId);
    }

    /// <summary>
    /// Keeps the strongest unchosen option and groups the remaining candidates, including
    /// any probability mass omitted when the original decision was saved.
    /// </summary>
    /// <param name="trace">Evidence retained for one sampled decision.</param>
    /// <returns>The strongest rival, the remaining candidate count and their combined probability.</returns>
    public static DecisionBranches Branches(DecisionTrace trace)
    {
        var others = trace.Candidates.Where(c => c.AffordanceId != trace.SelectedAffordanceId);
        var rival = others.MaxBy(c => c.Probability);
        var hidden = others.Where(c => c.AffordanceId != rival?.AffordanceId).Sum(c => c.Probability);
        return new(rival, trace.CandidateCount - (rival is null ? 1 : 2), hidden + trace.OtherProbability);
    }
}
