namespace IsometricTownSimulation.Intelligence;

/// <summary>
/// Generates a repeatable stream of pseudorandom numbers.
/// </summary>
/// <remarks>
/// A stream is an ordered sequence that advances with each call to <see cref="Next"/>.
/// <see cref="Derive"/> combines the simulation seed with a stream ID, such as a resident ID,
/// to produce the starting state for that stream.
/// </remarks>
internal sealed class SeededRandom(ulong seed)
{
    /// <summary>Derives a repeatable starting state for an independent random stream.</summary>
    /// <param name="seed">Seed shared by the entire simulation.</param>
    /// <param name="stream">Stable stream identifier, such as a resident ID.</param>
    /// <returns>Initial state for this seed and stream.</returns>
    public static ulong Derive(int seed, int stream)
    {
        var z = unchecked((ulong)(long)seed + (ulong)(stream + 1) * 0x9E3779B97F4A7C15UL);
        return Mix(z);
    }

    internal static ulong Mix(ulong z)
    {
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    internal static double Uniform(ulong key) => (Mix(key) >> 11) * (1.0 / 9007199254740992.0);

    public ulong State { get; set; } = seed;

    /// <summary>Advances the stream once and converts its high 53 output bits into a uniform draw.</summary>
    /// <returns>A value from zero inclusive to one exclusive.</returns>
    public double Next()
    {
        State += 0x9E3779B97F4A7C15UL;
        return Uniform(State);
    }
    public double Between(double low, double high) => low + Next() * (high - low);
}
