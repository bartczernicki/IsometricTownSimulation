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

    /// <summary>Maps a signed cell coordinate to the dense central grid.</summary>
    /// <param name="x">The cell index along X.</param>
    /// <param name="z">The cell index along Z.</param>
    /// <returns>The flat array index, or -1 for a cell handled by the sparse lookup.</returns>
    private static int Index(int x, int z)
    {
        x += Half;
        z += Half;
        return (uint)x < Side && (uint)z < Side ? x * Side + z : -1;
    }

    /// <summary>Looks up a grid cell without allocating a bucket for an unseen location.</summary>
    /// <param name="x">The cell index along X.</param>
    /// <param name="z">The cell index along Z.</param>
    /// <returns>The live item list, which can be empty after clearing, or <see langword="null"/> for an unallocated cell.</returns>
    public List<T>? Get(int x, int z)
    {
        var index = Index(x, z);
        return index >= 0 ? bins[index] : outside?.GetValueOrDefault((x, z));
    }

    /// <summary>Adds an item to its grid cell and records the cell when its first item arrives.</summary>
    /// <param name="x">The cell index along X.</param>
    /// <param name="z">The cell index along Z.</param>
    /// <param name="value">The item to include in subsequent neighborhood queries.</param>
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

    /// <summary>Empties occupied cells while retaining their lists for the next index rebuild.</summary>
    public void Clear()
    {
        foreach (var (_, _, bin) in occupied) bin.Clear();
        occupied.Clear();
    }
}
