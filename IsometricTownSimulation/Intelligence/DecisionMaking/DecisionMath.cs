namespace IsometricTownSimulation.Intelligence.DecisionMaking;

/// <summary>Explains a recorded choice without reevaluating the resident or drawing a new sample.</summary>
internal static class DecisionMath
{
    internal static readonly (string Label, Func<UtilityBreakdown, double> Contribution)[] Factors =
    [
        ("Hunger", b => b.Hunger), ("Fatigue", b => b.Fatigue), ("Social", b => b.Social),
        ("Stimulation", b => b.Stimulation), ("Safety", b => b.Safety), ("Comfort", b => b.Comfort),
        ("Work obligation", b => b.WorkObligation), ("Personality", b => b.Personality),
        ("Schedule", b => b.Schedule), ("Preference", b => b.Preference), ("Familiarity", b => b.Familiarity),
        ("Travel cost", b => b.TravelCost), ("Weather", b => b.Weather),
        ("Assistance", b => b.Assistance), ("Destination", b => b.Destination)
    ];

    internal static double MaxUtility(DecisionTrace trace) => trace.Candidates.Max(c => c.Utility);

    // The history stores the temperature. The live town slider may have changed since this choice.
    internal static double RandomnessAtDecision(DecisionTrace trace) =>
        (trace.Temperature - ActivitySelection.MinimumTemperature) / ActivitySelection.TemperatureScale;

    internal readonly record struct DrawRange(ChoiceEstimate? Candidate, double Start, double End,
        int Count = 1, double? GroupProbability = null)
    {
        internal double Probability => Candidate?.Probability ?? GroupProbability ?? End - Start;
    }

    /// <summary>Restores the draw order from the saved probabilities without resampling.</summary>
    internal static DrawRange[] DrawRanges(DecisionTrace trace)
    {
        if (trace.DrawRank is int rank)
            return RankedRanges(trace, rank);

        // Older saves used destination ID order and ranked choices only after sampling.
        if (trace.Candidates.Count == trace.CandidateCount && trace.OtherProbability == 0)
        {
            var ordered = trace.Candidates.OrderBy(c => c.AffordanceId, StringComparer.Ordinal).ToArray();
            var ranges = new DrawRange[ordered.Length];
            var start = 0d;
            for (var i = 0; i < ordered.Length; i++)
            {
                var candidate = ordered[i];
                var end = ActivitySelection.RangeEnd(start, candidate.Probability, i == ordered.Length - 1);
                if (candidate.AffordanceId == trace.SelectedAffordanceId)
                {
                    if (Math.Abs(start - trace.IntervalStart) > 1e-12 || Math.Abs(end - trace.IntervalEnd) > 1e-12)
                        return GroupedRanges(trace);
                    start = trace.IntervalStart;
                    end = trace.IntervalEnd;
                }
                ranges[i] = new(candidate, start, end);
                start = end;
            }
            return ranges;
        }
        return GroupedRanges(trace);
    }

    private static DrawRange[] RankedRanges(DecisionTrace trace, int rank)
    {
        // A winner beyond the retention limit takes the last saved slot. Its rank
        // tells us how many unnamed options precede it and how many follow it.
        var saved = trace.Candidates.Count;
        var before = Math.Max(0, rank - saved);
        var after = trace.CandidateCount - saved - before;
        var ranges = new DrawRange[saved + (before > 0 ? 1 : 0) + (after > 0 ? 1 : 0)];
        var start = 0d;
        var next = 0;
        for (var i = 0; i < saved; i++)
        {
            var candidate = trace.Candidates[i];
            var end = ActivitySelection.RangeEnd(start, candidate.Probability, i + 1 == trace.CandidateCount);
            if (candidate.AffordanceId == trace.SelectedAffordanceId)
            {
                if (before > 0)
                    ranges[next++] = new(null, start, trace.IntervalStart, before, after == 0 ? trace.OtherProbability : null);
                start = trace.IntervalStart;
                end = trace.IntervalEnd;
            }
            ranges[next++] = new(candidate, start, end);
            start = end;
        }
        if (after > 0)
            ranges[next] = new(null, start, 1, after, before == 0 ? trace.OtherProbability : null);
        return ranges;
    }

    private static DrawRange[] GroupedRanges(DecisionTrace trace)
    {
        // Omitted probabilities can lie on both sides of the winner, even in separate gaps.
        var ranges = new List<DrawRange>(3);
        if (trace.IntervalStart > 0) ranges.Add(new(null, 0, trace.IntervalStart));
        ranges.Add(new(trace.SelectedCandidate, trace.IntervalStart, trace.IntervalEnd));
        if (trace.IntervalEnd < 1) ranges.Add(new(null, trace.IntervalEnd, 1));
        return ranges.ToArray();
    }

    internal static double Weight(double utility, double maxUtility, double temperature) =>
        Math.Exp((utility - maxUtility) / temperature);

    private static double RetainedWeight(DecisionTrace trace, double maxUtility, double temperature)
    {
        var sum = 0d;
        foreach (var candidate in trace.Candidates)
            sum += Weight(candidate.Utility, maxUtility, temperature);
        return sum;
    }

    /// <summary>Recovers the total weight of all options at the recorded temperature.</summary>
    internal static double TotalWeight(DecisionTrace trace)
    {
        // Detailed histories retain the highest score even when the winner was in the tail.
        // Use the share of all retained candidates to avoid dividing by a tiny winning chance.
        var retained = RetainedWeight(trace, MaxUtility(trace), trace.Temperature);
        return retained / (1 - trace.OtherProbability);
    }

    /// <summary>Estimates the same option's chance at another randomness setting with the scores held fixed.</summary>
    internal static double? IllustrativeChance(DecisionTrace trace, double randomness)
    {
        // The combined probability of missing options only applies at the original temperature.
        if (trace.Candidates.Count != trace.CandidateCount) return null;
        var temperature = ActivitySelection.Temperature(randomness);
        var max = MaxUtility(trace);
        return Weight(trace.SelectedCandidate.Utility, max, temperature) / RetainedWeight(trace, max, temperature);
    }
}
