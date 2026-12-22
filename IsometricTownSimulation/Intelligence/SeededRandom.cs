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
    public static ulong Derive(int seed, int stream)
    {
        var z = unchecked((ulong)(long)seed + (ulong)(stream + 1) * 0x9E3779B97F4A7C15UL);
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }
    public ulong State { get; set; } = seed;
    public double Next()
    {
        State += 0x9E3779B97F4A7C15UL;
        var z = State;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return ((z ^ (z >> 31)) >> 11) * (1.0 / 9007199254740992.0);
    }
    public double Between(double low, double high) => low + Next() * (high - low);
}
