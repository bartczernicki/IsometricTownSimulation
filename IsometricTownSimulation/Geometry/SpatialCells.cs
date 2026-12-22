using System.Runtime.InteropServices;

namespace IsometricTownSimulation.Geometry;

/// <summary>
/// Indexes objects by grid cell so the simulation can find nearby residents and vehicles.
/// Cells beyond the central grid use the same coordinates in a sparse lookup.
/// </summary>
internal sealed class SpatialCells<T>
{
    public const double Size = 8;
    private const int Half = 16, Side = Half * 2;
    private readonly List<T>?[] bins = new List<T>[Side * Side];
    private readonly List<(int X, int Z, List<T> Items)> occupied = [];
    private Dictionary<(int, int), List<T>>? outside;

    public ReadOnlySpan<(int X, int Z, List<T> Items)> Occupied => CollectionsMarshal.AsSpan(occupied);

    // Maplewood fits in the dense window; off-map observations use the same cell keys.
    private static int Index(int x, int z)
    {
        x += Half;
        z += Half;
        return (uint)x < Side && (uint)z < Side ? x * Side + z : -1;
    }

    public List<T>? Get(int x, int z)
    {
        var index = Index(x, z);
        return index >= 0 ? bins[index] : outside?.GetValueOrDefault((x, z));
    }

    public void Add(int x, int z, T value)
    {
        List<T> bin;
        var index = Index(x, z);
        if (index >= 0) bin = bins[index] ??= [];
        else
        {
            outside ??= [];
            if (!outside.TryGetValue((x, z), out var old)) outside[(x, z)] = bin = [];
            else bin = old;
        }
        if (bin.Count == 0) occupied.Add((x, z, bin));
        bin.Add(value);
    }

    public void Clear()
    {
        foreach (var (_, _, bin) in occupied) bin.Clear();
        occupied.Clear();
    }
}
