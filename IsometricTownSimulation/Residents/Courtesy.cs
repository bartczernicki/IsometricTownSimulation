using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Layouts;
using IsometricTownSimulation.Transportation.Roads;
using IsometricTownSimulation.Transportation.Vehicles;
using static IsometricTownSimulation.TownSimulation;

namespace IsometricTownSimulation.Residents;

/// <summary>
/// Helps pedestrians find room for a waiting driver without stepping into traffic.
/// </summary>
internal sealed class Courtesy(TownSimulation town)
{
    /// <summary>
    /// A short safety interruption breaks sidewalk/parking mutual yielding. Retreat along
    /// safe pavement, then give the merging driver time; never abandon an admitted crossing.
    /// </summary>
    internal bool GiveDriverRoom(Resident n, double dt)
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
                if (!WalkDetours.WalkingBodyClear(n.Position, next, town.Society.NearbyCars(next, 6), 0))
                { n.CourtesyPoint = null; n.GoalNode = -1; return false; }
                n.Walking = true; n.Yaw = Math.Atan2(delta.X, delta.Z);
                n.Position = next;
                return true;
            }
            if (town.Elapsed < n.CourtesyUntil) return true;
            n.CourtesyPoint = null; n.GoalNode = -1;
        }
        // New yielding decisions happen in the vehicle phase, after all walkers
        // move. Continue any retreat above even if the driver has moved on.
        Car? blocker = null;
        BodyHull? tow = null;
        if (town.Recovery.Dispatch?.WaitingForWalker is { } tail && Society.PointInsideVehicle(n.Position, tail))
        {
            tow = tail;
            blocker = town.Recovery.Dispatch.Motor;
        }
        else if (town.Society.HasYieldingDriver)
            foreach (var candidate in town.Society.NearbyCars(n.Position, 8))
                if (candidate.Trip && candidate.Status == "Yielding to a neighbor" &&
                    NeedsRoom(n.Position, candidate))
                { blocker = candidate; break; }
        if (blocker is null) return false;
        var x = RoadColumns.MinBy(x => Math.Abs(n.Position.X - x));
        var outer = Math.CopySign(TownLayout.OuterAvenue, n.Position.X);
        if (n.Position.Z is >= 43 and <= 66 && Math.Abs(n.Position.X - outer) < Math.Abs(n.Position.X - x)) x = outer;
        var dx = Math.Abs(n.Position.X - x);
        var dz = town.RoadRows.Min(z => Math.Abs(n.Position.Z - z));
        var along = dx < dz ? new Point(0, 1) : new Point(1, 0);
        var onRoad = OnRoad(n.Position);
        var candidates = new List<Point> { n.Position + along * 2.5, n.Position - along * 2.5 };
        if (!onRoad)
        {
            // A turning car and adjacent parked vehicles can close both directions
            // along the curb. Also allow a short step to the side onto clear ground.
            var across = new Point(-along.Z, along.X);
            foreach (var side in new[] { -1, 1 })
            {
                var refuge = n.Position + across * (1.5 * side);
                candidates.Add(refuge);
                candidates.Add(refuge + along * 1.5);
                candidates.Add(refuge - along * 1.5);
            }
        }
        if (onRoad)
        {
            var z = town.RoadRows.MinBy(z => Math.Abs(n.Position.Z - z));
            // An off-graph final approach can leave a resident beside a stopped car.
            // Only an already trapped resident may use a body-safe curb refuge.
            foreach (var side in new[] { -5.1, 5.1 })
            {
                candidates.Add(new Point(n.Position.X, z + side));
                candidates.Add(new Point(x + side, n.Position.Z));
                // When directly beside a bumper, the perpendicular path can
                // graze its corner. Try a diagonal to the same curb as well.
                foreach (var shift in new[] { -1.5, 1.5 })
                {
                    candidates.Add(new Point(n.Position.X + shift, z + side));
                    candidates.Add(new Point(x + side, n.Position.Z + shift));
                }
                foreach (var otherSide in new[] { -5.1, 5.1 })
                    candidates.Add(new Point(x + side, z + otherSide));
            }
        }
        IEnumerable<Point> ordered = onRoad ? candidates.OrderBy(p => p.Distance(n.Position)) :
            candidates.OrderByDescending(p => p.Distance(blocker.Position)).Concat(ShortRefuges(n.Position, along, blocker, tow));
        foreach (var candidate in ordered)
        {
            // A second retreat must not carry a pedestrian past the outside verge.
            const double verge = TownLayout.SidewalkOffset + 1.5;
            var edge = candidate.Z is >= 32 and <= 83 ? TownLayout.OuterAvenue : RoadColumns[^1];
            if (Math.Abs(candidate.X) > edge + verge ||
                candidate.Z < town.RoadRows[0] - verge || candidate.Z > town.RoadRows[^1] + verge) continue;
            if (OnRoad(candidate) || tow.HasValue && Society.PointInsideVehicle(candidate, tow.Value)) continue;
            if (!WalkDetours.WalkingBodyClear(n.Position, candidate, town.Visitors.ActiveRoadUsers())) continue;
            var valid = true;
            var samples = Math.Max(8, (int)Math.Ceiling(candidate.Distance(n.Position) / .15));
            for (var k = 1; k <= samples; k++)
            {
                var p = n.Position + (candidate - n.Position) * (k / (double)samples);
                if (!onRoad && (OnRoad(p) || TownLayout.Obstacles.Any(w =>
                    p.X > w.MinX && p.X < w.MaxX && p.Z > w.MinZ && p.Z < w.MaxZ)))
                { valid = false; break; }
            }

            if (!valid) continue;
            n.CourtesyPoint = candidate; n.CourtesyUntil = town.Elapsed + 9;
            n.Path = ArraySegment<int>.Empty; n.GoalNode = -1;
            n.Detour.Clear(); n.DetourGoal = null;
            n.State = "Giving the driver room"; return true;
        }
        return false;
    }

    // A departing van can pivot toward a walker even as its center moves away.
    // Include the turning bumper that can stop the driver before the usual look-ahead.
    private static bool NeedsRoom(Point position, Car vehicle)
    {
        // Keep a step of clearance beyond the .15 walking margin. A walker waiting
        // just outside that margin can still block the first few degrees of a turn.
        var margin = vehicle.Distance < vehicle.DepartureEnd ? .25 : .15;
        return Society.VehicleClearance(position, vehicle) < margin ||
            position.Distance(vehicle.Route.At(Math.Min(vehicle.Route.Length, vehicle.Distance + .4)).Position) < 3.5;
    }

    // At an outside verge a second parked car can cut the available curb
    // short. At a crossing only the strip between the corner and the road
    // may remain. Try those shorter moves after the full retreats fail.
    private static IEnumerable<Point> ShortRefuges(Point start, Point along, Car driver, BodyHull? tow)
    {
        // At a sharp turn a bumper can sweep across the corner and be
        // clear again by the normal look-ahead distance.
        if (tow == null)
        {
            var next = driver.Route.At(Math.Min(driver.Route.Length, driver.Distance + .05));
            tow = Society.VehicleHull(next.Position, next.Yaw, driver.Kind);
        }
        var turning = tow.Value;
        if (!Society.PointInsideVehicle(start, turning)) yield break;
        foreach (var side in new[] { -1, 1 })
        {
            var curb = start + along * (1.8 * side);
            if (!Society.PointInsideVehicle(curb, turning)) yield return curb;
        }
        for (var x = -1; x <= 1; x++)
        for (var z = -1; z <= 1; z++)
        {
            var step = start + new Point(.65 * x, .65 * z);
            if (!Society.PointInsideVehicle(step, turning)) yield return step;
        }
    }

    internal bool OnRoad(Point p) =>
        (p.Z is >= 43 and <= 66 && Math.Abs(Math.Abs(p.X) - TownLayout.OuterAvenue) < 4.3) ||
        (p.Z >= town.RoadRows[0] && p.Z <= town.RoadRows[^1] && RoadColumns.Any(x => Math.Abs(p.X - x) < 4.3)) ||
        town.RoadRows.Any(z => Math.Abs(p.X) <= Visitors.RoadHalfWidth(z) && Math.Abs(p.Z - z) < 4.3);
}
