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
    /// Breaks a standoff between a pedestrian and a yielding driver by finding a safe refuge,
    /// walking there, and briefly allowing the vehicle to pass.
    /// </summary>
    /// <param name="n">Pedestrian whose route may be interrupted to clear the vehicle’s path.</param>
    /// <param name="dt">Simulation seconds available for a retreat step.</param>
    /// <returns>True when the retreat or wait consumes the pedestrian’s movement for this step.</returns>
    internal bool GiveDriverRoom(Resident n, double dt)
    {
        if (n.CourtesyPoint is { } point)
        {
            var delta = point - n.Position;
            n.State = "Giving the driver room";
            if (delta.Length >= .00001)
            {
                var next = n.Position + delta.Normalized * Math.Min(delta.Length, n.Pace * dt);
                // Recheck the approved escape segment against moving bodies, not monotonic distance:
                // rounding a bumper can briefly reduce clearance without entering the vehicle.
                if (!town.SceneGeometry.WalkingPathClear(n.Position, next) ||
                    !WalkDetours.WalkingBodyClear(n.Position, next, town.Society.NearbyCars(next, 6), 0))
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
        if (town.Recovery.Dispatch?.WaitingForWalker is { } tail && Society.PointInsideVehicle(n.Position, tail))
            return TryRefuge(n, town.Recovery.Dispatch.Motor, tail);
        if (!town.Society.HasYieldingDriver) return false;
        foreach (var driver in town.Society.NearbyCars(n.Position, 8))
            if (driver.Trip && driver.Status == "Yielding to a neighbor" && NeedsRoom(n, driver))
                return TryRefuge(n, driver, null);
        return false;
    }

    /// <summary>Builds and ranks escape points only when a driver or tow actually needs room.</summary>
    private bool TryRefuge(Resident n, Car blocker, BodyHull? tow)
    {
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
            if (!town.SceneGeometry.WalkingPathClear(n.Position, candidate) ||
                !onRoad && town.WalkDetours.CrossesRoad(n.Position, candidate) ||
                !WalkDetours.WalkingBodyClear(n.Position, candidate, town.Visitors.ActiveRoadUsers())) continue;
            if (!RefugeFree(n, candidate)) continue;
            n.CourtesyPoint = candidate; n.CourtesyUntil = town.Elapsed + 9;
            n.Path = ArraySegment<int>.Empty; n.GoalNode = -1;
            n.Detour.Clear(); n.DetourGoal = null;
            n.State = "Giving the driver room"; return true;
        }
        return false;
    }

    // Keep reservations distinct. Walkers squeezed together by a turning tow
    // may need several short steps to separate. Each one must increase the gap.
    private bool RefugeFree(Resident walker, Point candidate)
    {
        foreach (var other in town.ActiveResidents)
        {
            if (other == walker) continue;
            // A play position belongs to the pupil heading there, even before arrival.
            if (walker.Activity == "recess" && other.Activity == "recess" &&
                town.Schedule.Duties.TryGetValue(other.Id, out var peer) && !peer.Returning &&
                candidate.Distance(peer.Target) < .7) return false;
            if (other.CourtesyPoint is { } reserved && reserved.Distance(candidate) < .7) return false;
            if (other.VehicleId.HasValue || other.VisitStage == "inside") continue;
            var gap = other.Position.Distance(candidate);
            if (gap < .7 && gap <= other.Position.Distance(walker.Position)) return false;
        }
        return true;
    }

    /// <summary>
    /// Checks both the current bumper and the next part of the route because a turning van’s
    /// bumper can approach a pedestrian as its center moves away.
    /// </summary>
    /// <param name="walker">Pedestrian whose position is checked against the waiting driver.</param>
    /// <param name="vehicle">Yielding vehicle whose departure or turn may be obstructed.</param>
    /// <returns>True if the pedestrian is within the clearance margin or near the upcoming maneuver.</returns>
    private static bool NeedsRoom(Resident walker, Car vehicle)
    {
        // Keep a step of clearance beyond the .15 walking margin. A walker waiting
        // just outside that margin can still block the first few degrees of a turn.
        var margin = vehicle.Distance < vehicle.DepartureEnd ? .25 : .15;
        if (Society.VehicleClearance(walker.Position, vehicle) < margin) return true;
        var next = vehicle.Route.At(Math.Min(vehicle.Route.Length, vehicle.Distance + .4));
        if (walker.Activity != "recess") return walker.Position.Distance(next.Position) < 3.5;
        // A van yielding at a crossing can be beside the class yet two metres
        // clear of the pavement. Check its projected body plus a full pupil gap
        // before breaking the line for a detour. Each step still checks traffic.
        var body = Society.VehicleHull(next.Position, next.Yaw, vehicle.Kind);
        return Society.VehicleClearance(walker.Position, body) < margin + .68;
    }

    /// <summary>
    /// Tries shorter retreats when parked cars, crossings, or the verge limit available pavement.
    /// </summary>
    /// <param name="start">Pedestrian’s current position.</param>
    /// <param name="along">Unit direction along the curb.</param>
    /// <param name="driver">Vehicle whose next heading determines the turning footprint.</param>
    /// <param name="tow">Optional projected tow footprint to use in place of the driver’s next pose.</param>
    /// <returns>Candidate points outside the turning footprint, still subject to road and obstacle checks.</returns>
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
        // A turning bumper can already be holding the walker against a wall
        // even if the next pose swings clear of their current position.
        if (!Society.PointInsideVehicle(start, turning) && Society.VehicleClearance(start, driver) >= .2) yield break;
        foreach (var side in new[] { -1, 1 })
        {
            var curb = start + along * (1.8 * side);
            if (!Society.PointInsideVehicle(curb, turning)) yield return curb;
        }
        // Between two bicycles a full stride can hit the other rack.
        // Try a smaller step only if it also clears the pending turn.
        foreach (var size in new[] { .65, .25 })
        for (var x = -1; x <= 1; x++)
        for (var z = -1; z <= 1; z++)
        {
            if (x == 0 && z == 0) continue;
            var step = start + new Point(size * x, size * z);
            if (!Society.PointInsideVehicle(step, turning)) yield return step;
        }
    }

    /// <summary>Tests the road strips along the main grid and the outer avenues.</summary>
    /// <param name="p">World position under consideration for a pedestrian.</param>
    /// <returns>True when the point lies within a road strip.</returns>
    internal bool OnRoad(Point p) =>
        (p.Z is >= 43 and <= 66 && Math.Abs(Math.Abs(p.X) - TownLayout.OuterAvenue) < 4.3) ||
        (p.Z >= town.RoadRows[0] && p.Z <= town.RoadRows[^1] && RoadColumns.Any(x => Math.Abs(p.X - x) < 4.3)) ||
        town.RoadRows.Any(z => Math.Abs(p.X) <= Visitors.RoadHalfWidth(z) && Math.Abs(p.Z - z) < 4.3);
}
