using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Layouts;
using IsometricTownSimulation.Residents;
using IsometricTownSimulation.Transportation.Vehicles;
using static IsometricTownSimulation.TownSimulation;

namespace IsometricTownSimulation.Transportation.Roads;

/// <summary>
/// Finds short walking detours around obstructions while respecting roads, buildings, and vehicles.
/// </summary>
internal sealed class WalkDetours(TownSimulation town)
{
    /// <summary>
    /// Searches for or reuses a short path around parked vehicles and fixed obstacles and advances one step.
    /// Rechecks the next step against current obstacles and delays retries after a failed search.
    /// </summary>
    /// <param name="n">The pedestrian whose cached detour and walking state may change.</param>
    /// <param name="target">The walking waypoint to reach without entering a road.</param>
    /// <param name="dt">Duration of the movement step in simulation seconds.</param>
    /// <returns><see langword="true"/> if a detour step was taken. A successful step need not reach the target.</returns>
    internal bool WalkDetour(Resident n, Point target, double dt)
    {
        if (n.Crossing) return false;
        if (n.Position.Distance(target) < .01) { n.Detour.Clear(); n.DetourGoal = null; return false; }
        if (n.Detour.Count == 0 && n.DetourGoal is { } cached && cached.Distance(target) <= .2 && town.Elapsed < n.DetourRetry) return false;
        // A failed search or a car entering a planned detour clears the path.
        // Replan once the retry time expires, even if the goal did not change.
        if (n.Detour.Count == 0 || n.DetourGoal is not { } old || old.Distance(target) > .2)
        {
            n.Detour.Clear(); n.DetourGoal = target;
            // A driver waiting to pull out can stay beside the curb for an
            // entire signal cycle. Walk past, still checking every moving pose.
            var obstacles = town.Society.NearbyCars(n.Position, 12)
                .Where(c => c.Parking || c.Broken || c.CurrentBay >= 0 && c.Velocity < .05).ToArray();
            var points = new List<Point> { n.Position, target };
            // A short off-network approach can be blocked by a post or a planter.
            // Add its outside corners to the same search used for parked cars.
            if (town.SceneGeometry.BlockingFixture(n.Position, target) is { } item)
            {
                // A walker beside the playground gate may need to regain the
                // sidewalk before turning past the next building.
                points.Add(new(n.Position.X, target.Z));
                points.Add(new(target.X, n.Position.Z));
                var dx = item.HalfWidth + SceneGeometry.WalkingRadius + .05;
                var dz = item.HalfDepth == 0 ? dx : item.HalfDepth + SceneGeometry.WalkingRadius + .05;
                points.Add(new(item.X - dx, item.Z - dz));
                points.Add(new(item.X - dx, item.Z + dz));
                points.Add(new(item.X + dx, item.Z - dz));
                points.Add(new(item.X + dx, item.Z + dz));
            }
            foreach (var curb in TownLayout.CottageRefuges)
                if (curb.Distance(n.Position) < 12) points.Add(curb);
            foreach (var c in obstacles)
            {
                var hull = Society.VehicleHull(c.Position, c.Yaw, c.Kind);
                foreach (var along in new[] { -1, 1 }) foreach (var side in new[] { -1, 1 })
                    // Stay just outside the .15 walking margin. The corner beside
                    // a perpendicular row of parked cars can be a narrow passage.
                    points.Add(hull.Center + hull.Forward * (along * (hull.Length + .2)) + hull.Side * (side * (hull.Width + .2)));
            }
            var frontier = new PriorityQueue<int, double>(); frontier.Enqueue(0, 0);
            var costs = new Dictionary<int, double> { [0] = 0 }; var previous = new Dictionary<int, int>();
            while (frontier.TryDequeue(out var current, out _))
            {
                if (current == 1) break;
                for (var next = 1; next < points.Count; next++)
                {
                    if (current == next || !WalkingSegmentClear(points[current], points[next], obstacles)) continue;
                    var cost = costs[current] + points[current].Distance(points[next]);
                    if (costs.TryGetValue(next, out var known) && cost >= known) continue;
                    costs[next] = cost; previous[next] = current;
                    frontier.Enqueue(next, cost + points[next].Distance(target));
                }
            }
            if (!previous.ContainsKey(1)) { n.DetourRetry = town.Elapsed + 1; return false; }
            var ids = new List<int> { 1 };
            while (ids[^1] != 0) ids.Add(previous[ids[^1]]);
            ids.Reverse(); n.Detour = ids.Skip(1).Select(id => points[id]).ToList();
        }
        if (n.Detour.Count == 0) return false;
        var delta = n.Detour[0] - n.Position;
        var nextPoint = n.Position + delta.Normalized * Math.Min(delta.Length, n.WalkingPace * dt);
        if (town.NightWalks.SleeperBlocks(n, nextPoint) || !WalkingSegmentClear(n.Position, nextPoint, town.Society.NearbyCars(nextPoint, 6).ToArray()))
        { n.Detour.Clear(); n.DetourRetry = town.Elapsed + .5; return false; }
        n.Position = nextPoint; n.Yaw = Math.Atan2(delta.X, delta.Z); n.Walking = true;
        n.State = town.SceneGeometry.WalkingPathClear(n.Position, target)
            ? "Walking around a parked vehicle" : "Walking around an obstacle";
        if (n.Position.Distance(n.Detour[0]) < .01) n.Detour.RemoveAt(0);
        if (n.Detour.Count == 0) n.DetourGoal = null;
        return true;
    }

    /// <summary>
    /// Finds a bicycle approach or nearby walking node on the same curb so road crossings
    /// use the graph’s reservations and the route avoids residential lots.
    /// </summary>
    /// <param name="point">The position where the walk joins or leaves the graph.</param>
    /// <returns>The selected node ID, falling back to the closest node by distance if every approach is blocked.</returns>
    internal int NearestWalkNode(Point point)
    {
        if (town.Bicycles.Approaches.TryGetValue(point, out var approach) &&
            town.SceneGeometry.WalkingPathClear(point, town.Walks[approach].Position)) return approach;

        // A breakdown or call for help can start in a road or inside a fixture.
        // Every segment from there is blocked, so use the usual fallback directly.
        var closest = town.Walks.MinBy(node => node.Position.Distance(point))!;
        if (CrossesRoad(point, point) || !town.SceneGeometry.WalkingPositionClear(point)) return closest.Id;

        // Test the closest approach first to avoid checking paths across town.
        // Use squared distances for reachable nodes to preserve the original tie order.
        var nearest = closest.Id;
        var best = CanJoinWalk(point, closest.Position) ? (closest.Position - point).LengthSquared : double.PositiveInfinity;
        foreach (var node in town.Walks)
        {
            var distance = (node.Position - point).LengthSquared;
            if (node == closest || distance >= best || !CanJoinWalk(point, node.Position)) continue;
            nearest = node.Id;
            best = distance;
        }
        return nearest;
    }

    private bool CanJoinWalk(Point point, Point node) =>
        town.SceneGeometry.WalkingPathClear(point, node) && !CrossesRoad(point, node) &&
        !CutsThrough(point, node, residentialLots);

    // A door can be closer than either corner from the sidewalk behind a
    // building. Join via a corner instead of taking a diagonal through a
    // courtyard or the garden beds. Exact doors and points already inside
    // the garden can still use their normal graph connections.
    private static readonly VehicleObstacle[] residentialLots = TownLayout.Obstacles
        .Where(lot => lot.Id.StartsWith("home-", StringComparison.Ordinal) || lot.Id == "court-garden").ToArray();

    // Leave room for shoulders outside each picket fence. A narrow opening
    // down the middle is the walkable path from the gate to the door.
    private static readonly VehicleObstacle[] cottageLots = [
        .. TownLayout.CottageSites.SelectMany(c => new[] {
            c.Bounds(-c.FenceHalfWidth - .48, -.8, -4.75, c.FenceDepth + .65),
            c.Bounds(.8, c.FenceHalfWidth + .48, -4.75, c.FenceDepth + .65),
            c.Bounds(-.8, .8, -4.75, 3.5),
            c.Bounds(c.YardOffset - c.YardHalfWidth - .35, c.YardOffset + c.YardHalfWidth + .35, -2.7, 5.45)
        })
    ];

    /// <summary>Checks whether a direct walk would cut through a cottage, residential court or garden.</summary>
    /// <param name="from">The starting position, which may already lie inside a lot.</param>
    /// <param name="to">The proposed destination.</param>
    /// <returns><see langword="true"/> if the walk enters a protected area from outside it.</returns>
    internal static bool CutsThroughLot(Point from, Point to) =>
        CutsThroughCottage(from, to) || CutsThrough(from, to, residentialLots);

    internal static bool CutsThroughCottage(Point from, Point to) =>
        Math.Max(from.X, to.X) > 25 && Math.Min(from.Z, to.Z) < 15 && CutsThrough(from, to, cottageLots, allowExit: false);

    /// <summary>Tests a path against lot boundaries while allowing a walker to leave the lot they start in.</summary>
    /// <param name="from">The walker's initial position.</param>
    /// <param name="to">The proposed endpoint.</param>
    /// <param name="lots">The ground-level rectangles to test.</param>
    /// <param name="allowExit">Allow a resident to leave a lot, but never pass through its solid fixtures.</param>
    /// <returns><see langword="true"/> if the segment enters the interior of any other lot.</returns>
    private static bool CutsThrough(Point from, Point to, VehicleObstacle[] lots, bool allowExit = true)
    {
        foreach (var lot in lots)
        {
            if (Math.Max(from.Z, to.Z) <= lot.MinZ || Math.Min(from.Z, to.Z) >= lot.MaxZ ||
                Math.Max(from.X, to.X) <= lot.MinX || Math.Min(from.X, to.X) >= lot.MaxX) continue;
            if (allowExit && from.X >= lot.MinX && from.X <= lot.MaxX && from.Z >= lot.MinZ && from.Z <= lot.MaxZ) continue;
            var center = new Point((lot.MinX + lot.MaxX) / 2, (lot.MinZ + lot.MaxZ) / 2);
            if (SegmentRectangle(from - center, to - center, (lot.MaxX - lot.MinX) / 2, (lot.MaxZ - lot.MinZ) / 2))
                return true;
        }
        return false;
    }

    /// <summary>Validates a local detour segment against roads, cottage obstructions and vehicle bodies.</summary>
    /// <param name="a">The start of the proposed step.</param>
    /// <param name="b">The end of the proposed step.</param>
    /// <param name="cars">Nearby vehicles to treat as obstacles.</param>
    /// <returns><see langword="true"/> if the pedestrian can use the segment.</returns>
    private bool WalkingSegmentClear(Point a, Point b, IReadOnlyList<Car> cars) =>
        town.SceneGeometry.WalkingPathClear(a, b) && !CrossesRoad(a, b) && WalkingBodyClear(a, b, cars);

    private static readonly Point[] OuterStreets = [new(-TownLayout.OuterAvenue, 54.5), new(TownLayout.OuterAvenue, 54.5)];

    /// <summary>Tests a direct walk against the road grid, including the outer avenues and visitor approaches.</summary>
    /// <param name="a">The start of the walking segment.</param>
    /// <param name="b">The end of the walking segment.</param>
    /// <returns><see langword="true"/> if any part of the segment lies inside a roadway.</returns>
    internal bool CrossesRoad(Point a, Point b)
    {
        foreach (var extension in OuterStreets)
            if (SegmentRectangle(a - extension, b - extension, 4.3, 11.5)) return true;
        var centerZ = (town.RoadRows[0] + town.RoadRows[^1]) / 2;
        foreach (var x in RoadColumns)
            if (SegmentRectangle(a - new Point(x, centerZ), b - new Point(x, centerZ), 4.3, (town.RoadRows[^1] - town.RoadRows[0]) / 2)) return true;
        foreach (var z in town.RoadRows)
            if (SegmentRectangle(a - new Point(0, z), b - new Point(0, z), Visitors.RoadHalfWidth(z), 4.3)) return true;
        return false;
    }

    /// <summary>
    /// Tests a walking segment in each vehicle's local frame. A walker already in the
    /// safety margin can move away provided the path stays clear of the vehicle itself.
    /// </summary>
    /// <param name="a">The walker's current position.</param>
    /// <param name="b">The proposed position.</param>
    /// <param name="cars">Vehicles whose current footprints may block the walk.</param>
    /// <param name="padding">Extra clearance in meters around each side of the vehicle footprint.</param>
    /// <returns><see langword="true"/> if every vehicle permits the proposed step.</returns>
    internal static bool WalkingBodyClear(Point a, Point b, IEnumerable<Car> cars, double padding = .15)
    {
        foreach (var car in cars)
            if (!WalkingBodyClear(a, b, car, padding)) return false;
        return true;
    }

    /// <summary>Checks a single vehicle from either a nearby grid cell or a planned detour.</summary>
    internal static bool WalkingBodyClear(Point a, Point b, Car car, double padding = .15)
    {
        var hull = Society.VehicleHull(car.Position, car.Yaw, car.Kind);
        Point Local(Point p)
        {
            var d = p - hull.Center;
            return new(d.Dot(hull.Side), d.Dot(hull.Forward));
        }
        var start = Local(a);
        var end = Local(b);
        if (!SegmentRectangle(start, end, hull.Width + padding, hull.Length + padding)) return true;
        // A turning vehicle can bring the walker inside its safety margin.
        // Permit retreat only when the walk stays outside the body itself.
        var clearance = Society.VehicleClearance(a, hull);
        return clearance >= 0 && clearance < padding && Society.VehicleClearance(b, hull) > clearance &&
            !SegmentRectangle(start, end, hull.Width, hull.Length);
    }

    /// <summary>Clips a segment against an axis-aligned rectangle centered at the local origin.</summary>
    /// <param name="a">The first endpoint in the rectangle's coordinate frame.</param>
    /// <param name="b">The second endpoint in the same frame.</param>
    /// <param name="halfX">Distance from the center to either edge along X.</param>
    /// <param name="halfZ">Distance from the center to either edge along Z.</param>
    /// <returns><see langword="true"/> for an intersection with the interior, excluding contact only along an edge or corner.</returns>
    internal static bool SegmentRectangle(Point a, Point b, double halfX, double halfZ)
    {
        var min = 0.0; var max = 1.0;
        // Clip against both axes without allocating an array per visibility test.
        bool Clip(double start, double change, double half)
        {
            if (Math.Abs(change) < 1e-9) return Math.Abs(start) < half;
            var enter = (-half - start) / change; var exit = (half - start) / change;
            if (enter > exit) (enter, exit) = (exit, enter);
            min = Math.Max(min, enter); max = Math.Min(max, exit);
            return min < max;
        }
        return Clip(a.X, b.X - a.X, halfX) && Clip(a.Z, b.Z - a.Z, halfZ);
    }
}
