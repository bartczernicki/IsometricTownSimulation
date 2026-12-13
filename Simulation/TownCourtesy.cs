namespace Americana.Simulation;

public sealed partial class TownSimulation
{
    /// <summary>
    /// A short safety interruption breaks sidewalk/parking mutual yielding. Retreat along
    /// safe pavement, then give the merging driver time; never abandon an admitted crossing.
    /// </summary>
    private bool GiveDriverRoom(Neighbor n, double dt)
    {
        if (n.CourtesyPoint is { } point)
        {
            var delta = point - n.Position;
            n.State = "Giving the driver room";
            if (delta.Length > 1e-6)
            {
                var next = n.Position + delta.Normalized * Math.Min(delta.Length, n.Pace * dt);
                // Recheck the approved escape segment against moving bodies, not monotonic distance:
                // rounding a bumper can briefly reduce clearance without entering the vehicle.
                if (!WalkingBodyClear(n.Position, next, NearbyCars(next, 6), .01))
                { n.CourtesyPoint = null; n.GoalNode = -1; return false; }
                n.Walking = true; n.Yaw = Math.Atan2(delta.X, delta.Z);
                n.Position = next;
                return true;
            }
            if (elapsed < n.CourtesyUntil) return true;
            n.CourtesyPoint = null; n.GoalNode = -1;
        }
        Car? blocker = null;
        foreach (var candidate in NearbyCars(n.Position, 8))
            if (candidate.Trip && candidate.Status == "Yielding to a neighbor" &&
                (InsideVehicle(n.Position, candidate) || n.Position.Distance(candidate.Route.At(Math.Min(candidate.Route.Length, candidate.Distance + .4)).Position) < 3.5))
            { blocker = candidate; break; }
        if (blocker is null) return false;
        var dx = RoadX.Min(x => Math.Abs(n.Position.X - x)); var dz = RoadZ.Min(z => Math.Abs(n.Position.Z - z));
        var along = dx < dz ? new Point(0, 1) : new Point(1, 0);
        var onRoad = OnRoad(n.Position);
        var candidates = new List<Point> { n.Position + along * 2.5, n.Position - along * 2.5 };
        if (onRoad)
        {
            var x = RoadX.MinBy(x => Math.Abs(n.Position.X - x));
            var z = RoadZ.MinBy(z => Math.Abs(n.Position.Z - z));
            // An off-graph final approach can leave a resident beside a stopped car.
            // Only an already trapped resident may use a body-safe curb refuge.
            foreach (var side in new[] { -5.1, 5.1 })
            {
                candidates.Add(new Point(n.Position.X, z + side));
                candidates.Add(new Point(x + side, n.Position.Z));
                foreach (var otherSide in new[] { -5.1, 5.1 })
                    candidates.Add(new Point(x + side, z + otherSide));
            }
        }
        var ordered = onRoad ? candidates.OrderBy(p => p.Distance(n.Position)) : candidates.OrderByDescending(p => p.Distance(blocker.Position));
        foreach (var candidate in ordered)
        {
            if (OnRoad(candidate)) continue;
            if (!WalkingBodyClear(n.Position, candidate, cars.Take(traffic).Where(c => !c.Pending))) continue;
            var valid = true;
            var samples = Math.Max(8, (int)Math.Ceiling(candidate.Distance(n.Position) / .15));
            for (var k = 1; k <= samples; k++)
            {
                var p = n.Position + (candidate - n.Position) * (k / (double)samples);
                if (!onRoad && OnRoad(p)) { valid = false; break; }
            }

            if (!valid) continue;
            n.CourtesyPoint = candidate; n.CourtesyUntil = elapsed + 9;
            n.Path.Clear(); n.GoalNode = -1;
            n.Detour.Clear(); n.DetourGoal = null;
            n.State = "Giving the driver room"; return true;
        }
        return false;
    }

    private bool OnRoad(Point p) =>
        (p.Z >= RoadZ[0] && p.Z <= RoadZ[^1] && RoadX.Any(x => Math.Abs(p.X - x) < 4.3)) ||
        (p.X >= RoadX[0] && p.X <= RoadX[^1] && RoadZ.Any(z => Math.Abs(p.Z - z) < 4.3));
}
