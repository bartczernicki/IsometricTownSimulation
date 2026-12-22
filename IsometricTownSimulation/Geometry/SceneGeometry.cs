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

    internal static double DistanceToParkedScenery(Point position)
    {
        var distance = double.PositiveInfinity;
        foreach (var car in ParkedCars) distance = Math.Min(distance, car.Distance(position));
        return distance;
    }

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

    // The square's furniture is outside the vehicle collision map.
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

    internal bool NearEntrance(Point mark)
    {
        foreach (var door in town.Walks)
            if (door.Entrance && SceneClearance(door.Position, door.Position + door.Outward * 3, mark) < 1.3)
                return true;
        return false;
    }

    internal static double SceneClearance(Point from, Point to, Point center)
    {
        var d = to - from;
        var c = center - from;
        var t = (c.X * d.X + c.Z * d.Z) / Math.Max(.0001, d.X * d.X + d.Z * d.Z);
        return center.Distance(from + d * Math.Clamp(t, 0, 1));
    }
}
