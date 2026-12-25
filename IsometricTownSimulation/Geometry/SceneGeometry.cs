using IsometricTownSimulation.Activities;
using IsometricTownSimulation.Layouts;
using IsometricTownSimulation.Transportation.Roads;

namespace IsometricTownSimulation.Geometry;

/// <summary>
/// Checks walking paths and standing positions against roads, vehicles, buildings, entrances, and street furniture.
/// </summary>
internal sealed class SceneGeometry(TownSimulation town)
{
    private static readonly Point[] FlowerBeds =
        [new(-8, -10), new(7.2, 10), new(-9.9, 8.1), new(4, -6), new(3.5, 10), new(-4.3, 10)];
    private static readonly TownLayout.ActivitySlot[] BenchSeats = TownLayout.ActivitySlots.Values
        .SelectMany(seats => seats).Where(s => s.Id.StartsWith("bench-", StringComparison.Ordinal)).ToArray();

    private static readonly Point[] ParkedCars = TownLayout.ParkedScenery.Select(c => new Point(c.X, c.Z)).ToArray();

    /// <summary>Measures separation from the fixed cars that form part of the town scenery.</summary>
    /// <param name="position">The proposed location of a parking space.</param>
    /// <returns>Distance to the nearest scenery car, or positive infinity if none are present.</returns>
    internal static double DistanceToParkedScenery(Point position)
    {
        var distance = double.PositiveInfinity;
        foreach (var car in ParkedCars) distance = Math.Min(distance, car.Distance(position));
        return distance;
    }

    /// <summary>Checks a short walking path against roads, nearby vehicles and ground-level obstacles.</summary>
    /// <param name="start">The resident's initial position, used to find nearby vehicles.</param>
    /// <param name="end">The proposed endpoint of the walk.</param>
    /// <returns><see langword="true"/> if the resident can walk the segment without encountering those obstructions.</returns>
    internal bool ClearScenePath(Point start, Point end)
    {
        if (town.WalkDetours.CrossesRoad(start, end) || !WalkDetours.WalkingBodyClear(start, end, town.Society.NearbyCars(start, 13))) return false;
        foreach (var wall in TownLayout.Obstacles)
        {
            var center = new Point((wall.MinX + wall.MaxX) / 2, (wall.MinZ + wall.MaxZ) / 2);
            if (WalkDetours.SegmentRectangle(start - center, end - center,
                (wall.MaxX - wall.MinX) / 2 - .01, (wall.MaxZ - wall.MinZ) / 2 - .01)) return false;
        }
        return true;
    }

    /// <summary>
    /// Checks a standing position against the square’s fixtures, beds, and benches,
    /// which are outside the vehicle collision map.
    /// </summary>
    /// <param name="mark">The proposed standing position.</param>
    /// <returns><see langword="true"/> if the position is clear of the fixtures or lies outside the square.</returns>
    internal static bool StandingRoom(Point mark)
    {
        if (Math.Abs(mark.X) > 15 || Math.Abs(mark.Z) > 15) return true;
        if (mark.Distance(new(2, 1.5)) < 3.85 || mark.Distance(DailySchedule.Bandstand) < 2.55 ||
            Math.Abs(mark.X + 7) < 2.7 && Math.Abs(mark.Z + 6) < 2.7) return false;
        foreach (var bed in FlowerBeds)
            if (Math.Abs(mark.X - bed.X) < 2 && Math.Abs(mark.Z - bed.Z) < 1.15) return false;
        foreach (var seat in BenchSeats)
            if (mark.Distance(new(seat.X, seat.Z)) < 1) return false;
        return true;
    }

    /// <summary>Tests whether a standing position would obstruct a doorway or its approach.</summary>
    /// <param name="mark">The proposed standing position.</param>
    /// <returns><see langword="true"/> if the position lies within 1.3 meters of any entrance's outward approach segment.</returns>
    internal bool NearEntrance(Point mark)
    {
        foreach (var door in town.Walks)
            if (door.Entrance && SceneClearance(door.Position, door.Position + door.Outward * 3, mark) < 1.3)
                return true;
        return false;
    }

    /// <summary>Projects a point onto a finite path to measure the nearest approach.</summary>
    /// <param name="from">The start of the path.</param>
    /// <param name="to">The end of the path.</param>
    /// <param name="center">The point to measure from.</param>
    /// <returns>Distance in meters from the point to its projection, clamped to the path endpoints.</returns>
    internal static double SceneClearance(Point from, Point to, Point center)
    {
        var d = to - from;
        var c = center - from;
        var t = (c.X * d.X + c.Z * d.Z) / Math.Max(.0001, d.X * d.X + d.Z * d.Z);
        return center.Distance(from + d * Math.Clamp(t, 0, 1));
    }
}
