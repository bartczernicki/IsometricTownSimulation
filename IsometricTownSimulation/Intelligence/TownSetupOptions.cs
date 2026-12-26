using System.Text.Json;

namespace IsometricTownSimulation.Intelligence;

/// <summary>Describes the population and choice settings to use before the first town snapshot.</summary>
/// <param name="Seed">Reproducible town identifier. The story always takes place in 1946.</param>
/// <param name="People">Number of residents active at launch, from 0 to <see cref="MaxPeople"/>.</param>
/// <param name="Traffic">Number of vehicles active at launch, from 0 to <see cref="MaxTraffic"/>.</param>
/// <param name="Sociability">Multiplier for social motivation, from 0 to 2.</param>
/// <param name="Randomness">Choice temperature control, from 0 to 1.</param>
/// <param name="Profile">Distributions used to generate each resident's initial traits and needs.</param>
/// <param name="BaseRecall">Baseline probability of recalling a known activity, from 0 to 1.</param>
/// <param name="TravelVariation">Travel-time standard deviation divided by the usual duration, from 0 to 0.5.</param>
public sealed record TownSetupOptions(int Seed = 1946, int People = 240, int Traffic = 60,
    double Sociability = 1, double Randomness = IntelligenceWorld.DefaultRandomness, DistributionProfile Profile = default,
    double BaseRecall = IntelligenceWorld.DefaultBaseRecall, double TravelVariation = IntelligenceWorld.DefaultTravelVariation)
{
    /// <summary>Largest seed accepted by the setup form and the in-game seed control.</summary>
    public const int MaxSeed = 1_000_000;

    /// <summary>Maximum number of active residents in the autonomous town.</summary>
    public const int MaxPeople = 300;

    /// <summary>Maximum number of local vehicles, excluding visitors and supply trucks.</summary>
    public const int MaxTraffic = 80;

    /// <summary>Checks a setup before preview, launch or restoration.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A setting is outside its supported range.</exception>
    public void Validate()
    {
        if (Seed is < 1 or > MaxSeed) throw new ArgumentOutOfRangeException(nameof(Seed));
        if (People is < 0 or > MaxPeople) throw new ArgumentOutOfRangeException(nameof(People));
        if (Traffic is < 0 or > MaxTraffic) throw new ArgumentOutOfRangeException(nameof(Traffic));
        if (!double.IsFinite(Sociability) || Sociability is < 0 or > 2)
            throw new ArgumentOutOfRangeException(nameof(Sociability));
        if (!double.IsFinite(Randomness) || Randomness is < 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(Randomness));
        if (!double.IsFinite(BaseRecall) || BaseRecall is < 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(BaseRecall));
        if (!double.IsFinite(TravelVariation) || TravelVariation is < 0 or > .5)
            throw new ArgumentOutOfRangeException(nameof(TravelVariation));
        Profile.Validate();
    }

    /// <summary>Generates a new town identifier independently of the simulation's random streams.</summary>
    /// <param name="previousSeed">Current value in the setup form, excluded from this roll.</param>
    /// <returns>An integer from 1 through <see cref="MaxSeed"/> to reuse unchanged at launch.</returns>
    public static int RandomSeed(int previousSeed) =>
        RandomSeed(previousSeed, Random.Shared, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

    /// <summary>Combines independent draws with a single clock reading, retrying an immediate repeat.</summary>
    /// <param name="previousSeed">Seed to exclude.</param>
    /// <param name="random">Random source for the setup form.</param>
    /// <param name="unixMilliseconds">Current UTC milliseconds since the Unix epoch.</param>
    /// <returns>The next valid seed, even when several clicks share the same timestamp.</returns>
    internal static int RandomSeed(int previousSeed, Random random, long unixMilliseconds)
    {
        int seed;
        do
        {
            seed = (int)((random.Next(MaxSeed) + unixMilliseconds) % MaxSeed) + 1;
        }
        while (seed == previousSeed);
        return seed;
    }

    /// <summary>Encodes the settings for the worker or a saved town.</summary>
    /// <returns>JSON containing the resolved seed and distribution choices.</returns>
    public string ToJson() => JsonSerializer.Serialize(this, IntelligenceJsonContext.Default.TownSetupOptions);

    /// <summary>Reads the exact settings selected when a town was created.</summary>
    /// <param name="json">Settings saved alongside a town or sent to its worker.</param>
    /// <returns>Validated inputs for generating the population.</returns>
    /// <exception cref="JsonException">The settings are malformed or null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A setting is outside its supported range.</exception>
    public static TownSetupOptions FromJson(string json)
    {
        var options = JsonSerializer.Deserialize(json, IntelligenceJsonContext.Default.TownSetupOptions)
            ?? throw new JsonException("Town setup is missing.");
        options.Validate();
        return options;
    }
}
