using System.Runtime.InteropServices;
using IsometricTownSimulation.Geometry;

namespace IsometricTownSimulation.Intelligence.Perception;

/// <summary>
/// Indexes outdoor pedestrians by position for nearby-resident searches and crowd counts.
/// </summary>
/// <remarks>
/// <see cref="Rebuild"/> groups active pedestrians into eight-unit cells on the X-Z plane.
/// <see cref="Nearby"/> searches the surrounding cells and returns observations within the requested radius.
/// <see cref="FillCrowds"/> counts pedestrians within four units, up to nine per resident.
/// Pedestrian counts include the resident themselves. Riders receive a count of nearby pedestrians.
/// </remarks>
internal sealed class SpatialHash
{
    private const double Cell = SpatialCells<AgentSample>.Size, CrowdRadius = 4;
    private const int MaxCrowd = 9;
    private readonly SpatialCells<AgentSample> cells = new();
    private static readonly (int X, int Z)[] forward = [(0, 1), (1, -1), (1, 0), (1, 1)];

    private static (int, int) Key(double x, double z) => ((int)Math.Floor(x / Cell), (int)Math.Floor(z / Cell));

    /// <summary>Replaces the spatial index with this tick's active outdoor pedestrians.</summary>
    /// <param name="observations">Physical samples to group by world position.</param>
    public void Rebuild(ReadOnlySpan<AgentSample> observations)
    {
        cells.Clear();
        foreach (ref readonly var observation in observations)
        {
            if (!observation.Active || observation.Inside || observation.VehicleId is not null) continue;
            var (x, z) = Key(observation.X, observation.Z);
            cells.Add(x, z, observation);
        }
    }

    /// <summary>
    /// Counts pedestrians within four world units, checking each pedestrian pair only once. Riders receive
    /// counts without adding to them.
    /// </summary>
    /// <param name="counts">Output indexed by resident ID, cleared first and capped at nine per resident.</param>
    /// <param name="observations">Samples from the current index rebuild, including riders.</param>
    public void FillCrowds(Span<int> counts, ReadOnlySpan<AgentSample> observations)
    {
        counts.Clear();
        var occupied = cells.Occupied;
        foreach (var (_, _, people) in occupied)
            foreach (var person in people) counts[person.Id] = 1;

        // Each eligible pedestrian counts themselves. Test each pair once,
        // including across cell boundaries, and credit both residents.
        foreach (var (x, z, people) in occupied)
        {
            var group = CollectionsMarshal.AsSpan(people);
            if (group.Length > 1) Accumulate(group, group, counts, sameCell: true);
            foreach (var (dx, dz) in forward)
                if (cells.Get(x + dx, z + dz) is { Count: > 0 } other)
                    Accumulate(group, CollectionsMarshal.AsSpan(other), counts, sameCell: false);
        }

        // Riders see the walkers around them without adding to their crowd.
        foreach (ref readonly var person in observations)
            if (person is { Active: true, Inside: false, VehicleId: not null })
                counts[person.Id] = CountCrowd(person.X, person.Z);
    }

    /// <summary>Credits both pedestrians in each nearby pair while respecting the crowd count cap.</summary>
    /// <param name="first">Pedestrians in the first cell.</param>
    /// <param name="second">The same group or pedestrians in a neighboring cell.</param>
    /// <param name="counts">Running counts indexed by resident ID.</param>
    /// <param name="sameCell">Whether both spans refer to one cell so self-pairs and repeated pairs can be skipped.</param>
    private static void Accumulate(ReadOnlySpan<AgentSample> first, ReadOnlySpan<AgentSample> second,
        Span<int> counts, bool sameCell)
    {
        for (var i = 0; i < first.Length; i++)
        {
            ref readonly var a = ref first[i];
            ref var aCount = ref counts[a.Id];
            for (var j = sameCell ? i + 1 : 0; j < second.Length; j++)
            {
                ref readonly var b = ref second[j];
                ref var bCount = ref counts[b.Id];
                if (aCount == MaxCrowd && bCount == MaxCrowd) continue;
                var dx = a.X - b.X;
                var dz = a.Z - b.Z;
                if (dx * dx + dz * dz > CrowdRadius * CrowdRadius) continue;
                if (aCount < MaxCrowd) aCount++;
                if (bCount < MaxCrowd) bCount++;
            }
        }
    }

    /// <summary>
    /// Counts pedestrians near a rider by searching only cells that can intersect the four-unit radius.
    /// </summary>
    /// <param name="x">Rider's world X coordinate.</param>
    /// <param name="z">Rider's world Z coordinate.</param>
    /// <returns>Number of outdoor pedestrians within range, capped at nine.</returns>
    private int CountCrowd(double x, double z)
    {
        var (cx, cz) = Key(x, z);
        var (fromX, toX) = CrowdOffsets(x, cx);
        var (fromZ, toZ) = CrowdOffsets(z, cz);
        var count = 0;
        for (var dx = fromX; dx <= toX; dx++)
            for (var dz = fromZ; dz <= toZ; dz++)
                if (cells.Get(cx + dx, cz + dz) is { } list)
                    foreach (var observation in list)
                    {
                        var offsetX = observation.X - x;
                        var offsetZ = observation.Z - z;
                        if (offsetX * offsetX + offsetZ * offsetZ <= CrowdRadius * CrowdRadius && ++count == MaxCrowd)
                            return count;
                    }
        return count;
    }

    /// <summary>Restricts a crowd search to neighboring cells within reach along one axis.</summary>
    /// <param name="coordinate">World coordinate of the query point on the selected axis.</param>
    /// <param name="cell">Cell index containing the query coordinate.</param>
    /// <returns>Inclusive lower and upper offsets from the current cell.</returns>
    private static (int From, int To) CrowdOffsets(double coordinate, int cell)
    {
        var lower = cell * Cell;
        var upper = lower + Cell;
        // Preserve the full scan for coordinates whose cell index cannot represent them.
        if (cell is int.MinValue or int.MaxValue || coordinate < lower || coordinate >= upper) return (-1, 1);
        return (coordinate - lower > CrowdRadius ? 0 : -1, upper - coordinate > CrowdRadius ? 0 : 1);
    }

    /// <summary>Scans the cells overlapping a search radius and filters by exact distance.</summary>
    /// <param name="x">World X coordinate of the search origin.</param>
    /// <param name="z">World Z coordinate of the search origin.</param>
    /// <param name="radius">Inclusive search radius in world units.</param>
    /// <returns>Indexed pedestrian observations within the radius, including the caller if present.</returns>
    public IEnumerable<AgentSample> Nearby(double x, double z, double radius)
    {
        var (cx, cz) = Key(x, z);
        var range = (int)Math.Ceiling(radius / Cell);
        for (var dx = -range; dx <= range; dx++) for (var dz = -range; dz <= range; dz++)
            if (cells.Get(cx + dx, cz + dz) is { } list)
                foreach (var observation in list)
                    if ((observation.X - x) * (observation.X - x) + (observation.Z - z) * (observation.Z - z) <= radius * radius)
                        yield return observation;
    }
}
