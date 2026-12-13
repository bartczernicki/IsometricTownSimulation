namespace Americana.Simulation;

public sealed partial class TownSimulation
{
    private bool WalkDetour(Neighbor n, Point target, double dt)
    {
        if (n.Crossing) return false;
        if (n.Position.Distance(target) < .01) { n.Detour.Clear(); n.DetourGoal = null; return false; }
        if (n.Detour.Count == 0 && n.DetourGoal is { } cached && cached.Distance(target) <= .2 && elapsed < n.DetourRetry) return false;
        if (n.DetourGoal is not { } old || old.Distance(target) > .2)
        {
            n.Detour.Clear(); n.DetourGoal = target;
            var obstacles = NearbyCars(n.Position, 12).Where(c => c.Parking || c.Broken).Distinct().ToArray();
            var points = new List<Point> { n.Position, target };
            foreach (var c in obstacles)
            {
                var hull = VehicleHull(c.Position, c.Yaw, c.Kind);
                foreach (var along in new[] { -1, 1 }) foreach (var side in new[] { -1, 1 })
                    points.Add(hull.Center + hull.Forward * (along * (hull.Length + .3)) + hull.Side * (side * (hull.Width + .3)));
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
            if (!previous.ContainsKey(1)) { n.DetourRetry = elapsed + 1; return false; }
            var ids = new List<int> { 1 };
            while (ids[^1] != 0) ids.Add(previous[ids[^1]]);
            ids.Reverse(); n.Detour = ids.Skip(1).Select(id => points[id]).ToList();
        }
        if (n.Detour.Count == 0) return false;
        var delta = n.Detour[0] - n.Position;
        var nextPoint = n.Position + delta.Normalized * Math.Min(delta.Length, n.Pace * dt);
        if (!WalkingSegmentClear(n.Position, nextPoint, NearbyCars(nextPoint, 6).ToArray()))
        { n.Detour.Clear(); n.DetourRetry = elapsed + .5; return false; }
        n.Position = nextPoint; n.Yaw = Math.Atan2(delta.X, delta.Z); n.Walking = true;
        n.State = "Walking around a parked vehicle";
        if (n.Position.Distance(n.Detour[0]) < .01) n.Detour.RemoveAt(0);
        if (n.Detour.Count == 0) n.DetourGoal = null;
        return true;
    }

    private bool WalkingSegmentClear(Point a, Point b, IReadOnlyList<Car> cars)
    {
        var centerZ = (RoadZ[0] + RoadZ[^1]) / 2;
        foreach (var x in RoadX)
            if (SegmentRectangle(a - new Point(x, centerZ), b - new Point(x, centerZ), 4.3, (RoadZ[^1] - RoadZ[0]) / 2)) return false;
        foreach (var z in RoadZ)
            if (SegmentRectangle(a - new Point(0, z), b - new Point(0, z), (RoadX[^1] - RoadX[0]) / 2, 4.3)) return false;
        return WalkingBodyClear(a, b, cars);
    }

    private static bool WalkingBodyClear(Point a, Point b, IEnumerable<Car> cars, double padding = .15)
    {
        foreach (var car in cars)
        {
            var hull = VehicleHull(car.Position, car.Yaw, car.Kind);
            Point Local(Point p)
            {
                var d = p - hull.Center;
                return new(d.X * hull.Side.X + d.Z * hull.Side.Z, d.X * hull.Forward.X + d.Z * hull.Forward.Z);
            }
            var start = Local(a); var end = Local(b);
            if (!SegmentRectangle(start, end, hull.Width + padding, hull.Length + padding)) continue;
            if (padding == .15 && VehicleClearance(a, car) >= 0 && VehicleClearance(b, car) > VehicleClearance(a, car) &&
                !SegmentRectangle(start, end, hull.Width, hull.Length)) continue;
            return false;
        }
        return true;
    }

    private static bool SegmentRectangle(Point a, Point b, double halfX, double halfZ)
    {
        var min = 0.0; var max = 1.0;
        foreach (var (start, change, half) in new[] { (a.X, b.X - a.X, halfX), (a.Z, b.Z - a.Z, halfZ) })
        {
            if (Math.Abs(change) < 1e-9) { if (Math.Abs(start) >= half) return false; continue; }
            var enter = (-half - start) / change; var exit = (half - start) / change;
            if (enter > exit) (enter, exit) = (exit, enter);
            min = Math.Max(min, enter); max = Math.Min(max, exit);
            if (min >= max) return false;
        }
        return true;
    }
}
