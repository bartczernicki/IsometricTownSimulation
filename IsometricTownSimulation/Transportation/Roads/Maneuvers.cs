using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Layouts;
using IsometricTownSimulation.Residents;
using IsometricTownSimulation.Transportation.Recovery;
using IsometricTownSimulation.Transportation.Vehicles;
using static IsometricTownSimulation.TownSimulation;

namespace IsometricTownSimulation.Transportation.Roads;

/// <summary>
/// Checks the space a vehicle will sweep through before admitting a turn or crossing.
/// </summary>
internal sealed class Maneuvers(TownSimulation town)
{
    /// <summary>Limits a crossing check to the recorded exit or a short distance beyond the junction.</summary>
    /// <param name="car">The vehicle whose route bounds the check.</param>
    /// <param name="stop">The junction stop being traversed.</param>
    /// <returns>The route distance at the end of the checked interval, capped at the route length.</returns>
    internal static double JunctionEnd(Car car, Stop stop) =>
        Math.Min(car.Route.Length, stop.ExitDistance ?? stop.Distance + 9);

    /// <summary>
    /// Checks the latest intersection reservation and all live grants for conflicting movements.
    /// In autonomous mode, independent turns may share a junction if their swept paths are clear.
    /// </summary>
    /// <param name="car">The vehicle requesting entry.</param>
    /// <param name="stop">The stop that identifies the requested turn.</param>
    /// <returns><see langword="true"/> if another vehicle's occupancy or granted movement conflicts with entry.</returns>
    internal bool JunctionBlocked(Car car, Stop stop)
    {
        var node = stop.Node;
        if (!town.Autonomous)
            return town.Reservations.TryGetValue(node, out var slot) && slot.Car != car.Id && town.OccupiesIntersection(slot.Car, node);
        foreach (var other in town.Society.NearbyCars(town.Streets[node].Position, 18))
        {
            if (other == car || !town.OccupiesIntersection(other.Id, node)) continue;
            // Keep the entire junction clear for a coupled trailer.
            if (town.Recovery.Dispatch is { Stage: RecoveryStage.Towing } && (other.Id == VehicleRecovery.Wrecker || car.Id == VehicleRecovery.Wrecker)) return true;
            var end = JunctionEnd(car, stop);
            if (CorridorHits(car, car.Distance, end, other.Position, other.Yaw, other.Kind)) return true;
            if (!other.Trip) continue;
            // A route can revisit a junction. Match the grant at this location.
            var grant = LocalTurn(other, node);
            if (grant != null && CorridorsOverlap(car, car.Distance, end,
                    other, other.Distance, JunctionEnd(other, grant))) return true;
        }
        return false;
    }

    /// <summary>Locates the relevant pass through a junction that may appear several times along a route.</summary>
    /// <param name="car">The vehicle whose route progress identifies the current pass.</param>
    /// <param name="node">The street node ID of the junction.</param>
    /// <returns>The first nearby stop whose exit has not been passed, or <see langword="null"/> if none matches.</returns>
    internal static Stop? LocalTurn(Car car, int node) =>
        car.Route.Stops.FirstOrDefault(s => s.Node == node &&
            s.Distance < car.Distance + 16 && JunctionEnd(car, s) >= car.Distance);

    /// <summary>Compares a walker's swept footprint with every remaining segment of the vehicle's turn.</summary>
    /// <param name="car">The vehicle approaching or crossing the junction.</param>
    /// <param name="stop">The junction stop that bounds the turn.</param>
    /// <param name="from">The pedestrian's current position.</param>
    /// <param name="to">The proposed endpoint of the walk.</param>
    /// <returns><see langword="true"/> if the walker and vehicle would use overlapping space during their movements.</returns>
    internal static bool PedestrianSweep(Car car, Stop stop, Point from, Point to)
    {
        var pedestrian = new BodyHull(from, new(1, 0), new(0, 1), .35, .35);
        foreach (var run in car.Route.SweptRuns(car.Distance, JunctionEnd(car, stop)))
            if (SweepsOverlap(Society.VehicleHull(run.A, run.Yaw, car.Kind), run.B - run.A, pedestrian, to - from))
                return true;
        return false;
    }

    /// <summary>
    /// Checks a turn against the pedestrian's next crossing or retreat to the curb.
    /// A tow in progress requires exclusive use of the junction.
    /// </summary>
    /// <param name="car">The vehicle requesting the turn.</param>
    /// <param name="stop">The junction stop on the vehicle's route.</param>
    /// <param name="n">The resident whose crossing path may conflict with the turn.</param>
    /// <returns><see langword="true"/> if the pedestrian must be kept clear of the turn.</returns>
    internal bool PedestrianConflict(Car car, Stop stop, Resident n)
    {
        if (car.Id == VehicleRecovery.Wrecker && town.Recovery.Dispatch is { Stage: RecoveryStage.Towing }) return true;
        if (n.ReturningToCurb) return PedestrianSweep(car, stop, n.Position, town.Walks[n.Node].Position);
        // Missing or changing destinations must not expose a walker mid-road.
        if (n.Path.Count == 0 || n.Path[0] / 4 != stop.Node || n.Path[0] == n.Node) return n.Crossing;
        var target = town.Walks[n.Path[0]].Position;
        if (n.Activity == "recess") target = town.Scheduled.Recess.RecessCorner(n, target);
        return PedestrianSweep(car, stop, n.Position, target);
    }

    /// <summary>
    /// Checks and reserves the path for a vehicle leaving or approaching a parking space.
    /// A pullout that extends into the first junction must also qualify for a turn there.
    /// </summary>
    /// <param name="car">The vehicle whose maneuver limits, wait and intersection grants may change.</param>
    /// <returns><see langword="true"/> if movement may proceed, including when the maneuver is already granted or unnecessary.</returns>
    internal bool AdmitManeuver(Car car)
    {
        if (car.ManeuverUntil > car.Distance) return true;
        car.ManeuverUntil = 0;
        var end = car.Distance < car.DepartureEnd ? Math.Min(car.Route.Length, car.DepartureEnd + 2.5) :
            car.Distance >= car.ParkingStart - 6 ? car.Route.Length : 0;
        if (end == 0) return true;
        var first = car.Route.Stops[0];
        var sharedDeparture = car.Distance < car.DepartureEnd && first.Distance - StopGap < end;
        if (sharedDeparture)
        {
            // A near-corner pullout needs a turn at the junction too. Count its
            // wait so approaching walkers eventually give the driver a gap.
            car.StopTime += FixedStep;
            if (!town.SignalAllows(first) ||
                TownLayout.HasStopSign(first.Node, first.EastWest) && car.StopTime < PostedStopSeconds) return false;
            end = car.Route.Stops.Count == 1 ? car.Route.Length : JunctionEnd(car, first);
            var hasSlot = town.Reservations.TryGetValue(first.Node, out var slot);
            var occupied = JunctionBlocked(car, first);
            var pedestrianTurn = hasSlot && slot.VehiclesUntil <= town.Elapsed && !occupied && slot.PedestriansUntil > town.Elapsed;
            if (occupied || town.CrossingInUse(car, first, town.Population, pedestrianTurn) ||
                !town.HasExitRoom(car, first) || town.OlderLaneWaiter(car, first)) return false;
        }
        if (town.Elapsed < car.ManeuverRetry) return false;
        car.ManeuverRetry = town.Elapsed + .25;
        var inJunction = town.InGrantedJunction(car);
        foreach (var other in town.Visitors.ActiveRoadUsers())
        {
            if (other == car) continue;
            if (CorridorHits(car, car.Distance, end, other.Position, other.Yaw, other.Kind))
            { car.BlockedBy = other.Id; return false; }
            if (!other.Trip) continue;
            if (other.ManeuverUntil > other.Distance)
            {
                if (CorridorsOverlap(car, car.Distance, end, other, other.Distance, other.ManeuverUntil))
                { car.BlockedBy = other.Id; return false; }
            }
            else if (!inJunction && town.InGrantedJunction(other))
            {
                if (CorridorsOverlap(car, car.Distance, end, other, other.Distance, Math.Min(other.Route.Length, other.Distance + 12)))
                { car.BlockedBy = other.Id; return false; }
            }
        }
        car.ManeuverStart = car.Distance; car.ManeuverUntil = end;
        if (sharedDeparture)
        {
            car.Passed.Add(first.Node);
            car.Route.AccelerateUntil = car.Distance + 6;
            car.StopTime = 0;
            town.ReserveIntersection(first.Node, car.Id, town.Elapsed + 12);
        }
        return true;
    }

    /// <summary>Tests a section of a vehicle's route against a stationary vehicle footprint.</summary>
    /// <param name="car">The vehicle moving along its route.</param>
    /// <param name="start">The first distance to check along the route, in meters.</param>
    /// <param name="end">The last distance to check along the route, in meters.</param>
    /// <param name="position">The stationary vehicle's position.</param>
    /// <param name="yaw">The stationary vehicle's heading in radians.</param>
    /// <param name="kind">The vehicle type that determines the stationary footprint.</param>
    /// <returns><see langword="true"/> if the moving vehicle would encroach on the stationary footprint.</returns>
    internal static bool CorridorHits(Car car, double start, double end, Point position, double yaw, string kind)
    {
        if (car.Route.Length == 0) return false;
        var middle = car.Route.At((start + end) * .5).Position;
        if (!BodyHull.WithinReach(middle, position, Math.Abs(end - start))) return false;

        foreach (var run in car.Route.SweptRuns(start, end))
            if (SweptBodiesOverlap(run, car.Kind, (position, position, yaw), kind)) return true;
        return false;
    }

    /// <summary>Checks two planned movements for shared space without assuming synchronized speeds.</summary>
    /// <param name="a">The first vehicle.</param>
    /// <param name="startA">The starting distance along the first route.</param>
    /// <param name="endA">The ending distance along the first route.</param>
    /// <param name="b">The second vehicle.</param>
    /// <param name="startB">The starting distance along the second route.</param>
    /// <param name="endB">The ending distance along the second route.</param>
    /// <returns><see langword="true"/> if any pair of swept segments conflicts.</returns>
    internal static bool CorridorsOverlap(Car a, double startA, double endA, Car b, double startB, double endB)
    {
        // Reject the entire pair before clipping every segment of one
        // maneuver against every segment of the other.
        if (a.Route.Length == 0 || b.Route.Length == 0) return false;
        var middleA = a.Route.At((startA + endA) * .5).Position;
        var middleB = b.Route.At((startB + endB) * .5).Position;
        if (!BodyHull.WithinReach(middleA, middleB, Math.Abs(endA - startA) + Math.Abs(endB - startB))) return false;

        var otherRuns = b.Route.SweptRuns(startB, endB);
        foreach (var run in a.Route.SweptRuns(startA, endA))
            foreach (var other in otherRuns)
                if (SweptBodiesOverlap(run, a.Kind, other, b.Kind)) return true;
        return false;
    }

    /// <summary>Rejects widely separated segments before comparing the swept vehicle footprints.</summary>
    /// <param name="a">The first segment's endpoints and fixed heading in radians.</param>
    /// <param name="kindA">The vehicle type on the first segment.</param>
    /// <param name="b">The second segment's endpoints and fixed heading in radians.</param>
    /// <param name="kindB">The vehicle type on the second segment.</param>
    /// <returns><see langword="true"/> if the two sweeps overlap or come within the clearance margin.</returns>
    internal static bool SweptBodiesOverlap((Point A, Point B, double Yaw) a, string kindA, (Point A, Point B, double Yaw) b, string kindB)
    {
        var travelA = a.B - a.A; var travelB = b.B - b.A;
        if (!BodyHull.WithinReach(a.A + travelA * .5, b.A + travelB * .5, travelA.Length + travelB.Length)) return false;
        return SweepsOverlap(Society.VehicleHull(a.A, a.Yaw, kindA), travelA, Society.VehicleHull(b.A, b.Yaw, kindB), travelB);
    }

    /// <summary>Uses separating axes to compare two oriented rectangles swept over straight displacements.</summary>
    /// <param name="hullA">The first footprint at the start of its motion.</param>
    /// <param name="travelA">The first displacement vector, or zero for a stationary body.</param>
    /// <param name="hullB">The second footprint at the start of its motion.</param>
    /// <param name="travelB">The second displacement vector, or zero for a stationary body.</param>
    /// <returns><see langword="true"/> if no tested axis separates the sweeps by the required margin.</returns>
    private static bool SweepsOverlap(BodyHull hullA, Point travelA, BodyHull hullB, Point travelB)
    {
        var separation = hullB.Center + travelB * .5 - hullA.Center - travelA * .5;
        // Sweeps also need axes perpendicular to both paths. Keep all six
        // on the stack and skip the zero axis of a stationary vehicle.
        ReadOnlySpan<Point> axes = stackalloc Point[] { hullA.Forward, hullA.Side, hullB.Forward, hullB.Side,
            new Point(-travelA.Z, travelA.X).Normalized, new Point(-travelB.Z, travelB.X).Normalized };
        foreach (var axis in axes)
        {
            if (axis.Length < .001) continue;
            var extentA = hullA.ProjectedRadius(axis) + Math.Abs(travelA.Dot(axis)) * .5;
            var extentB = hullB.ProjectedRadius(axis) + Math.Abs(travelB.Dot(axis)) * .5;
            if (Math.Abs(separation.Dot(axis)) >= extentA + extentB + .05) return false;
        }
        return true;
    }

    /// <summary>
    /// Checks the proposed turn against active parking maneuvers, including the final
    /// approach when the route ends at a bay or a recovery stop.
    /// </summary>
    /// <param name="car">The vehicle approaching the junction.</param>
    /// <param name="stop">The stop that defines the crossing interval.</param>
    /// <returns><see langword="true"/> if another active maneuver occupies part of the proposed path.</returns>
    internal bool ManeuverBlocksJunction(Car car, Stop stop)
    {
        var end = (car.TargetBay >= 0 || town.Recovery.SpecialArrival(car, stop)) && ReferenceEquals(car.Route.Stops[^1], stop)
            ? car.Route.Length : JunctionEnd(car, stop);
        foreach (var other in town.Cars.Take(town.Traffic).Where(c => c != car && !c.Pending && c.Trip && c.ManeuverUntil > c.Distance))
            if (CorridorsOverlap(car, car.Distance, end, other, other.Distance, other.ManeuverUntil)) return true;
        return false;
    }
}
