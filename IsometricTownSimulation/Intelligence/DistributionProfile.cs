using System.Text.Json.Serialization;

namespace IsometricTownSimulation.Intelligence;

/// <summary>Resident characteristics available in the five-activity setup comparison.</summary>
public enum TownTrait
{
    Extraversion, Curiosity, Openness, Agreeableness, Patience, Generosity, RiskTolerance,
    Hunger, Fatigue, Social, Stimulation
}

/// <summary>Shapes applied to the original uniform draw before scaling to the characteristic's range.</summary>
public enum DistributionShape { Uniform, MostlyLow, Centered, MostlyHigh }

/// <summary>
/// Keeps one shape for each editable starting value. The default profile preserves the original draws.
/// </summary>
public readonly record struct DistributionProfile
{
    private static readonly TownTrait[] Traits = Enum.GetValues<TownTrait>();

    public DistributionShape Extraversion { get; init; }
    public DistributionShape Curiosity { get; init; }
    public DistributionShape Openness { get; init; }
    public DistributionShape Agreeableness { get; init; }
    public DistributionShape Patience { get; init; }
    public DistributionShape Generosity { get; init; }
    public DistributionShape RiskTolerance { get; init; }
    public DistributionShape Hunger { get; init; }
    public DistributionShape Fatigue { get; init; }
    public DistributionShape Social { get; init; }
    public DistributionShape Stimulation { get; init; }

    /// <summary>Number of characteristics whose initial distribution differs from the original town.</summary>
    [JsonIgnore]
    public int CustomCount
    {
        get
        {
            var count = 0;
            foreach (var trait in Traits)
                if (this[trait] != DistributionShape.Uniform) count++;
            return count;
        }
    }

    /// <summary>Gets the current distribution for a setup selection.</summary>
    /// <param name="trait">Personality trait or starting need selected in the form.</param>
    /// <exception cref="ArgumentOutOfRangeException">The trait is unknown.</exception>
    public DistributionShape this[TownTrait trait] => trait switch
    {
        TownTrait.Extraversion => Extraversion,
        TownTrait.Curiosity => Curiosity,
        TownTrait.Openness => Openness,
        TownTrait.Agreeableness => Agreeableness,
        TownTrait.Patience => Patience,
        TownTrait.Generosity => Generosity,
        TownTrait.RiskTolerance => RiskTolerance,
        TownTrait.Hunger => Hunger,
        TownTrait.Fatigue => Fatigue,
        TownTrait.Social => Social,
        TownTrait.Stimulation => Stimulation,
        _ => throw new ArgumentOutOfRangeException(nameof(trait))
    };

    /// <summary>Changes a single distribution while retaining every other selection.</summary>
    /// <param name="trait">Personality trait or starting need to edit.</param>
    /// <param name="shape">New shape for its original range.</param>
    /// <returns>A copy suitable for the next preview.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The trait is unknown.</exception>
    public DistributionProfile With(TownTrait trait, DistributionShape shape) => trait switch
    {
        TownTrait.Extraversion => this with { Extraversion = shape },
        TownTrait.Curiosity => this with { Curiosity = shape },
        TownTrait.Openness => this with { Openness = shape },
        TownTrait.Agreeableness => this with { Agreeableness = shape },
        TownTrait.Patience => this with { Patience = shape },
        TownTrait.Generosity => this with { Generosity = shape },
        TownTrait.RiskTolerance => this with { RiskTolerance = shape },
        TownTrait.Hunger => this with { Hunger = shape },
        TownTrait.Fatigue => this with { Fatigue = shape },
        TownTrait.Social => this with { Social = shape },
        TownTrait.Stimulation => this with { Stimulation = shape },
        _ => throw new ArgumentOutOfRangeException(nameof(trait))
    };

    /// <summary>Checks every restored shape before the first draw, including in an empty town.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The profile contains an unknown shape.</exception>
    internal void Validate()
    {
        foreach (var trait in Traits)
            if (!Enum.IsDefined(this[trait])) throw new ArgumentOutOfRangeException(trait.ToString());
    }
}
