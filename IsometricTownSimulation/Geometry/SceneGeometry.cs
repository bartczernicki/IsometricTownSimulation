using IsometricTownSimulation.Activities;
using IsometricTownSimulation.Layouts;
using IsometricTownSimulation.Transportation.Roads;

namespace IsometricTownSimulation.Geometry;

/// <summary>
/// Checks walking paths and standing positions against roads, vehicles, buildings, entrances, and street furniture.
/// </summary>
internal sealed class SceneGeometry(TownSimulation town)
{
    internal const double WalkingRadius = .32;
    private readonly SpatialCells<WalkingObstacle> fixtures = new();

    // Index the shoulder clearance once. A step only visits cells touched by its center line.
    private static int Cell(double value) => (int)Math.Floor(value / SpatialCells<WalkingObstacle>.Size);

    internal void IndexWalkingObstacles()
    {
        WalkingObstacle[] obstacles =
        [
            .. TownLayout.BuildingObstacles(), .. TownLayout.SquareObstacles,
            .. TownLayout.PlaygroundObstacles, .. TownLayout.StreetObstacles,
            .. town.Bicycles.Racks.Select(rack => rack.Rail)
        ];
        foreach (var item in obstacles)
        {
            var width = item.HalfWidth + WalkingRadius;
            var depth = item.HalfDepth == 0 ? width : item.HalfDepth + WalkingRadius;
            for (var x = Cell(item.X - width); x <= Cell(item.X + width); x++)
                for (var z = Cell(item.Z - depth); z <= Cell(item.Z + depth); z++)
                    fixtures.Add(x, z, item);
        }
    }

    /// <summary>Checks the same shoulder clearance for a standing mark as for a moving walker.</summary>
    internal bool WalkingPositionClear(Point position) => WalkingPathClear(position, position);

    /// <summary>Checks both endpoints and the entire walk between them.</summary>
    internal bool WalkingPathClear(Point from, Point to, TownLayout.ActivitySlot? seat = null)
    {
        // A reserved chair or bench is accessible only along its assigned aisle,
        // including the return walk when a reservation ends.
        string? allowed = null;
        if (seat?.SeatId is { } id)
        {
            var aisle = new Point(seat.ApproachX, seat.ApproachZ);
            var target = new Point(seat.X, seat.Z);
            if (SceneClearance(aisle, target, from) <= .13 && SceneClearance(aisle, target, to) <= .13)
                allowed = id;
        }
        return BlockingFixture(from, to, allowed) is null && !WalkDetours.CutsThroughCottage(from, to);
    }

    internal WalkingObstacle? BlockingFixture(Point from, Point to, string? seat = null)
    {
        var lastX = Cell(Math.Max(from.X, to.X));
        var lastZ = Cell(Math.Max(from.Z, to.Z));
        var firstZ = Cell(Math.Min(from.Z, to.Z));
        for (var x = Cell(Math.Min(from.X, to.X)); x <= lastX; x++)
        for (var z = firstZ; z <= lastZ; z++)
        {
            if (fixtures.Get(x, z) is not { } nearby) continue;
            foreach (var item in nearby)
            {
                if (item.Id == seat) continue;
                var center = new Point(item.X, item.Z);
                var width = item.HalfWidth + WalkingRadius;
                if (item.HalfDepth == 0
                    ? SceneClearance(from, to, center) < width
                    : WalkDetours.SegmentRectangle(from - center, to - center, width, item.HalfDepth + WalkingRadius))
                    return item;
            }
        }
        return null;
    }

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
    internal bool ClearScenePath(Point start, Point end) =>
        WalkingPathClear(start, end) && !town.WalkDetours.CrossesRoad(start, end) &&
        !town.Society.VehicleBlocksStep(start, end);

    // Keep unscheduled groups off the bandstand even when the stage is empty.
    internal bool StandingRoom(Point mark) =>
        WalkingPositionClear(mark) && mark.Distance(DailySchedule.Bandstand) >= 2.55;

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
        var t = d.LengthSquared == 0 ? 0 : c.Dot(d) / d.LengthSquared;
        return center.Distance(from + d * Math.Clamp(t, 0, 1));
    }
}
