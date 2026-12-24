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
        n.State = "Walking around a parked vehicle";
        if (n.Position.Distance(n.Detour[0]) < .01) n.Detour.RemoveAt(0);
        if (n.Detour.Count == 0) n.DetourGoal = null;
        return true;
    }

    // The nearest waypoint by distance can be across the road, particularly
    // at middle bays on a long block. Enter and leave the graph on this curb
    // so that the graph's crossing reservations govern every road crossing.
    internal int NearestWalkNode(Point point)
    {
        if (town.Bicycles.Approaches.TryGetValue(point, out var approach)) return approach;
        var nearest = -1;
        var best = double.PositiveInfinity;
        foreach (var node in town.Walks)
        {
            var delta = node.Position - point;
            var distance = delta.X * delta.X + delta.Z * delta.Z;
            if (distance >= best || CrossesRoad(point, node.Position) || CutsThroughLot(point, node.Position)) continue;
            nearest = node.Id;
            best = distance;
        }
        // A breakdown or a call for help may already be in the roadway.
        return nearest >= 0 ? nearest : town.Walks.MinBy(w => w.Position.Distance(point))!.Id;
    }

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
        }),
        .. TownLayout.CottageSites.Select(c => c.MailStand).Select(m =>
            new VehicleObstacle("mailbox", m.X + .25, m.Z - .72, m.X + 1.65, m.Z + .72))
    ];

    internal static bool CutsThroughLot(Point from, Point to) =>
        CutsThroughCottage(from, to) || CutsThrough(from, to, residentialLots);

    private static bool CutsThroughCottage(Point from, Point to) =>
        Math.Max(from.X, to.X) > 25 && Math.Min(from.Z, to.Z) < 15 && CutsThrough(from, to, cottageLots);

    private static bool CutsThrough(Point from, Point to, VehicleObstacle[] lots)
    {
        if (from == to) return false;
        foreach (var lot in lots)
        {
            if (Math.Max(from.Z, to.Z) <= lot.MinZ || Math.Min(from.Z, to.Z) >= lot.MaxZ ||
                Math.Max(from.X, to.X) <= lot.MinX || Math.Min(from.X, to.X) >= lot.MaxX) continue;
            if (from.X >= lot.MinX && from.X <= lot.MaxX && from.Z >= lot.MinZ && from.Z <= lot.MaxZ) continue;
            var center = new Point((lot.MinX + lot.MaxX) / 2, (lot.MinZ + lot.MaxZ) / 2);
            if (SegmentRectangle(from - center, to - center, (lot.MaxX - lot.MinX) / 2, (lot.MaxZ - lot.MinZ) / 2))
                return true;
        }
        return false;
    }

    private bool WalkingSegmentClear(Point a, Point b, IReadOnlyList<Car> cars) =>
        !CrossesRoad(a, b) && !CutsThroughCottage(a, b) && WalkingBodyClear(a, b, cars);

    private static readonly Point[] OuterStreets = [new(-TownLayout.OuterAvenue, 54.5), new(TownLayout.OuterAvenue, 54.5)];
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

    internal static bool WalkingBodyClear(Point a, Point b, IEnumerable<Car> cars, double padding = .15)
    {
        foreach (var car in cars)
        {
            var hull = Society.VehicleHull(car.Position, car.Yaw, car.Kind);
            Point Local(Point p)
            {
                var d = p - hull.Center;
                return new(d.X * hull.Side.X + d.Z * hull.Side.Z, d.X * hull.Forward.X + d.Z * hull.Forward.Z);
            }
            var start = Local(a); var end = Local(b);
            if (!SegmentRectangle(start, end, hull.Width + padding, hull.Length + padding)) continue;
            // If a vehicle moved close, permit walking out of its safety margin.
            // A path beginning outside the margin must also stay outside it,
            // or its first step can be blocked forever even though the end is clear.
            var clearance = Society.VehicleClearance(a, hull);
            if (clearance >= 0 && clearance < padding && Society.VehicleClearance(b, hull) > clearance &&
                !SegmentRectangle(start, end, hull.Width, hull.Length)) continue;
            return false;
        }
        return true;
    }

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
