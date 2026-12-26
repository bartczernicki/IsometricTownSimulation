namespace IsometricTownSimulation.Intelligence.DecisionMaking;

/// <summary>
/// Draws are addressed by resident, decision, destination and condition. Skipping a condition,
/// inspecting the town or changing discovery order cannot shift another option's draw.
/// </summary>
internal readonly struct EligibilitySampler(int seed, int resident, long decision, double baseline, double variation)
{
    private readonly ulong attempt = SeededRandom.Mix(SeededRandom.Derive(seed, resident) ^ (ulong)decision);
    private readonly double sigma = EligibilityTrace.Sigma(variation);

    internal EligibilityOption Check(in EligibilityOption option)
    {
        if (option.Protected) return option;
        var probability = option.RecallProbability(baseline);
        if (probability == 0) return option with { Failure = EligibilityFailure.Overlooked };
        if (probability == 1 && (sigma == 0 || option.Mean is not > 0)) return option;

        // Stable character hash, independent of process-specific string hashing.
        var key = attempt;
        foreach (var c in option.Id) key = unchecked((key ^ c) * 1099511628211UL);
        double? recall = null;
        if (probability < 1)
        {
            recall = SeededRandom.Uniform(key);
            if (recall >= probability)
                return option with { RecallDraw = recall, Failure = EligibilityFailure.Overlooked };
        }
        if (sigma == 0 || option.Mean is not > 0) return option with { RecallDraw = recall };

        // Box–Muller. 1 - U is strictly positive even when the uniform draw is zero.
        var radius = Math.Sqrt(-2 * Math.Log(1 - SeededRandom.Uniform(key ^ 0x9E3779B97F4A7C15UL)));
        var z = radius * Math.Cos(Math.Tau * SeededRandom.Uniform(key ^ 0xBF58476D1CE4E5B9UL));
        var minutes = EligibilityTrace.TravelSample(option.Mean.Value, sigma, z);
        return option with
        {
            RecallDraw = recall, NormalDraw = z, Sample = minutes,
            Failure = minutes > option.Limit ? EligibilityFailure.TooLate : EligibilityFailure.None
        };
    }
}
