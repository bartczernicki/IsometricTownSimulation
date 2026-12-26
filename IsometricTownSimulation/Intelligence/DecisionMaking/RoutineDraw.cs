namespace IsometricTownSimulation.Intelligence.DecisionMaking;

/// <summary>A complete, instantaneous choice independent of any ongoing physical assignment.</summary>
public sealed record RoutineDraw(DecisionTrace Trace)
{
    internal bool Valid(DecisionRecord d)
    {
        if (d.DecisionType != DecisionType.RoutineChoice || d.Priority != DecisionPriority.Flexible ||
            d.IsDuty || d.InterruptedDecisionId != null || d.ProbabilisticTrace != null ||
            d.SocialEvidence != null || d.HasEligibility || d.Eligibility != null || d.DestinationId != null ||
            string.IsNullOrWhiteSpace(d.Trigger.Eligibility) ||
            d.Outcome != DecisionOutcome.Completed || d.OutcomeTime != d.SimulationTime ||
            Trace is not { DecisionSource: DecisionSource.Routine, Candidates.Count: >= 2 and <= 3 } t ||
            t.Outcome != d.Outcome || t.OutcomeTime != d.OutcomeTime || t.OutcomeReason != d.OutcomeReason ||
            t.ResidentId != d.ResidentId || t.DecisionId != d.DecisionId || t.SimulationTime != d.SimulationTime ||
            t.OtherProbability != 0 || t.CandidateCount != t.Candidates.Count ||
            t.RandomDraw is not (>= 0 and < 1) || !double.IsFinite(t.Temperature) ||
            t.Temperature < ActivitySelection.Temperature(0) || t.Temperature > ActivitySelection.Temperature(3))
            return false;

        Span<double> probabilities = stackalloc double[t.CandidateCount];
        for (var i = 0; i < probabilities.Length; i++)
        {
            var c = t.Candidates[i];
            if (c is null || c.AffordanceId is not { Length: > 0 and <= 64 } ||
                c.DisplayName is not { Length: > 0 and <= 200 } || c.Activity != c.AffordanceId ||
                c.Reason is not { Length: > 0 and <= 500 } || c.Probability is not (>= 0 and <= 1) ||
                !double.IsFinite(c.Utility) || c.UtilityBreakdown is not { } points || c.Utility != points.Total ||
                c.Distance != null || i > 0 && ActivitySelection.CompareForDraw(t.Candidates[i - 1], c) >= 0)
                return false;
            probabilities[i] = c.Utility;
        }
        DecisionPolicy.SoftmaxInPlace(probabilities, t.Temperature);
        for (var i = 0; i < probabilities.Length; i++)
            if (Math.Abs(probabilities[i] - t.Candidates[i].Probability) > 1e-12) return false;

        var sample = ActivitySelection.Select(t.Candidates.ToList(), t.RandomDraw);
        return t.Candidates.Select(c => c.AffordanceId).Distinct().Count() == t.CandidateCount &&
            t.DrawRank == sample.DrawRank && t.IntervalStart == sample.IntervalStart && t.IntervalEnd == sample.IntervalEnd &&
            t.SelectedAffordanceId == sample.Choice.AffordanceId && d.Activity == sample.Choice.DisplayName &&
            d.OutcomeReason == sample.Choice.Reason;
    }
}
