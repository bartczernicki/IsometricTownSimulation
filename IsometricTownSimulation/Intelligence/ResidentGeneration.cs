using IsometricTownSimulation.Intelligence.Motivation;

namespace IsometricTownSimulation.Intelligence;

/// <summary>Shares the initial draw order between the setup charts and actual resident creation.</summary>
internal static class ResidentGeneration
{
    // Changing this order would give existing residents different tastes for the same seed.
    internal static readonly string[] Activities =
        ["eat", "rest", "socialize", "read", "explore", "work", "deliver", "assist", "shelter"];

    /// <summary>Draws the initial characteristics and activity preferences for a single resident.</summary>
    /// <param name="seed">Seed shared by the town.</param>
    /// <param name="id">Stable zero-based resident ID used to derive an independent stream.</param>
    /// <param name="profile">Shapes for the editable characteristics. Each still consumes one draw.</param>
    /// <param name="preferences">Destination for the nine tastes in <see cref="Activities"/> order.</param>
    /// <returns>The resident's traits, needs and stream positioned for the next routine draw.</returns>
    internal static (Personality Personality, NeedState Needs, SeededRandom Random) Generate(
        int seed, int id, in DistributionProfile profile, Span<double> preferences)
    {
        var rng = new SeededRandom(SeededRandom.Derive(seed, id));
        var personality = new Personality(
            Sample(rng, profile.Openness), rng.Next(), Sample(rng, profile.Extraversion),
            Sample(rng, profile.Agreeableness), rng.Next(), Sample(rng, profile.Patience),
            Sample(rng, profile.Curiosity), rng.Next(), Sample(rng, profile.Generosity),
            Sample(rng, profile.RiskTolerance), rng.Next());
        var needs = new NeedState(Sample(rng, profile.Hunger, .12, .65), Sample(rng, profile.Fatigue, .1, .6),
            Sample(rng, profile.Social, .1, .7), Sample(rng, profile.Stimulation, .15, .6), .05);
        for (var i = 0; i < Activities.Length; i++) preferences[i] = rng.Between(-.5, .5);
        return (personality, needs, rng);
    }

    /// <summary>Transforms one uniform draw and scales it to the original trait or need range.</summary>
    /// <param name="rng">Resident's private stream.</param>
    /// <param name="shape">Distribution to sample. Centered uses the inverse symmetric triangular CDF.</param>
    /// <param name="low">Lower bound of the original range.</param>
    /// <param name="high">Upper bound of the original range.</param>
    /// <returns>The shaped value in the requested range.</returns>
    private static double Sample(SeededRandom rng, DistributionShape shape, double low = 0, double high = 1)
    {
        var u = rng.Next();
        var value = shape switch
        {
            DistributionShape.Uniform => u,
            DistributionShape.MostlyLow => u * u,
            DistributionShape.Centered => u < .5 ? Math.Sqrt(.5 * u) : 1 - Math.Sqrt(.5 * (1 - u)),
            DistributionShape.MostlyHigh => 1 - (1 - u) * (1 - u),
            _ => throw new ArgumentOutOfRangeException(nameof(shape))
        };
        return low + (high - low) * value;
    }
}
