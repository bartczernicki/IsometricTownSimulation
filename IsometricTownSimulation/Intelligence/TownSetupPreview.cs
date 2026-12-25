using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Intelligence.Motivation;

namespace IsometricTownSimulation.Intelligence;

/// <summary>Starting values and illustrative free-choice odds for the same seeded neighbors.</summary>
/// <param name="Counts">Neighbor counts in five equal-width intervals from zero to one.</param>
/// <param name="Mean">Mean value of the selected characteristic, or null for an empty town.</param>
/// <param name="Probabilities">Mean chances of eating, resting, socializing, reading and exploring, or an empty array.</param>
public sealed record TownSetupPreview(int[] Counts, double? Mean, double[] Probabilities)
{
    /// <summary>Percentages rounded to tenths that total 100 for a nonempty population.</summary>
    public double[] Percentages { get; } = RoundPercentages(Probabilities);

    /// <summary>Compares five available, equally near activities with neutral schedule and familiarity.</summary>
    /// <param name="options">Current seed, profile, active population and choice settings.</param>
    /// <param name="trait">Starting value to show in the histogram.</param>
    /// <returns>A fresh preview that leaves live random streams and saved towns untouched.</returns>
    /// <remarks>Normalizes each neighbor's scores before averaging. Live duties, events and travel can change the outcome.</remarks>
    /// <exception cref="ArgumentOutOfRangeException">A setting or the selected characteristic is invalid.</exception>
    public static TownSetupPreview Create(TownSetupOptions options, TownTrait trait)
    {
        options.Validate();
        if (!Enum.IsDefined(trait)) throw new ArgumentOutOfRangeException(nameof(trait));

        var counts = new int[5];
        if (options.People == 0) return new(counts, null, []);

        var total = 0d;
        var temperature = ActivitySelection.Temperature(options.Randomness);
        var chances = new double[5];
        Span<double> scores = stackalloc double[chances.Length];
        Span<double> preferences = stackalloc double[ResidentGeneration.Activities.Length];
        for (var id = 0; id < options.People; id++)
        {
            var (personality, needs, _) = ResidentGeneration.Generate(options.Seed, id, options.Profile, preferences);
            var value = ValueOf(trait, personality, needs);
            counts[Math.Min((int)(value * counts.Length), counts.Length - 1)]++;
            total += value;

            // The first five tastes are in chart order. Every activity has the same travel cost.
            for (var i = 0; i < scores.Length; i++)
                scores[i] = DecisionPolicy.UtilityCore(personality, needs, ResidentGeneration.Activities[i],
                    0, preferences[i], 0, false, 0, options.Sociability, out _);
            DecisionPolicy.SoftmaxInPlace(scores, temperature);
            for (var i = 0; i < scores.Length; i++) chances[i] += scores[i] / options.People;
        }
        return new(counts, total / options.People, chances);
    }

    /// <summary>Reads the selected characteristic from a generated neighbor.</summary>
    /// <param name="trait">Characteristic shown in the histogram.</param>
    /// <param name="p">Resident's generated personality.</param>
    /// <param name="n">Resident's initial needs, before time advances.</param>
    /// <returns>The value on the zero-to-one chart scale.</returns>
    private static double ValueOf(TownTrait trait, Personality p, in NeedState n) => trait switch
    {
        TownTrait.Extraversion => p.Extraversion,
        TownTrait.Curiosity => p.Curiosity,
        TownTrait.Openness => p.Openness,
        TownTrait.Agreeableness => p.Agreeableness,
        TownTrait.Patience => p.Patience,
        TownTrait.Generosity => p.Generosity,
        TownTrait.RiskTolerance => p.RiskTolerance,
        TownTrait.Hunger => n.Hunger,
        TownTrait.Fatigue => n.Fatigue,
        TownTrait.Social => n.Social,
        TownTrait.Stimulation => n.Stimulation,
        _ => throw new ArgumentOutOfRangeException(nameof(trait))
    };

    /// <summary>Assigns leftover tenths to the largest fractional remainders in chart order.</summary>
    /// <param name="probabilities">Mean unrounded activity probabilities.</param>
    /// <returns>One display percentage per activity.</returns>
    private static double[] RoundPercentages(double[] probabilities)
    {
        var tenths = probabilities.Select(p => Math.Floor(p * 1000)).ToArray();
        var remainder = 1000 - (int)tenths.Sum();
        foreach (var i in Enumerable.Range(0, tenths.Length)
            .OrderByDescending(i => probabilities[i] * 1000 - tenths[i]).Take(remainder))
            tenths[i]++;
        return tenths.Select(t => t / 10).ToArray();
    }
}
