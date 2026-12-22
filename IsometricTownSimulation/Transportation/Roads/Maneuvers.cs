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
    internal static double JunctionEnd(Car car, Stop stop) =>
        Math.Min(car.Route.Length, stop.ExitDistance ?? stop.Distance + 9);

    // The slot records the latest grant and the pedestrian interval. Several
    // cars can now hold disjoint paths, so check every live grant in Passed.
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

    internal static Stop? LocalTurn(Car car, int node) =>
        car.Route.Stops.FirstOrDefault(s => s.Node == node &&
            s.Distance < car.Distance + 16 && JunctionEnd(car, s) >= car.Distance);

    internal static bool PedestrianSweep(Car car, Stop stop, Point from, Point to)
    {
        var pedestrian = new BodyHull(from, new(1, 0), new(0, 1), .35, .35);
        foreach (var run in car.Route.SweptRuns(car.Distance, JunctionEnd(car, stop)))
            if (SweepsOverlap(Society.VehicleHull(run.A, run.Yaw, car.Kind), run.B - run.A, pedestrian, to - from))
                return true;
        return false;
    }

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
            end = car.Route.Stops.Count == 1 ? car.Route.Length : Math.Min(car.Route.Length, first.ExitDistance ?? first.Distance + 9);
            var hasSlot = town.Reservations.TryGetValue(first.Node, out var slot);
            var occupied = JunctionBlocked(car, first);
            var pedestrianTurn = hasSlot && slot.VehiclesUntil <= town.Elapsed && !occupied && slot.PedestriansUntil > town.Elapsed;
            if (occupied || town.CrossingInUse(car, first, town.Population, pedestrianTurn) ||
                !town.HasExitRoom(car, first) || town.OlderLaneWaiter(car, first)) return false;
        }
        if (town.Elapsed < car.ManeuverRetry) return false;
        car.ManeuverRetry = town.Elapsed + .25;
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
            else if (!car.Passed.Any(id => car.Position.Distance(town.Streets[id].Position) < 9) &&
                other.Passed.Any(id => other.Position.Distance(town.Streets[id].Position) < 9))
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

    internal static bool CorridorHits(Car car, double start, double end, Point position, double yaw, string kind)
    {
        foreach (var run in car.Route.SweptRuns(start, end))
            if (SweptBodiesOverlap(run, car.Kind, (position, position, yaw), kind)) return true;
        return false;
    }

    internal static bool CorridorsOverlap(Car a, double startA, double endA, Car b, double startB, double endB)
    {
        var otherRuns = b.Route.SweptRuns(startB, endB);
        foreach (var run in a.Route.SweptRuns(startA, endA))
            foreach (var other in otherRuns)
                if (SweptBodiesOverlap(run, a.Kind, other, b.Kind)) return true;
        return false;
    }

    internal static bool SweptBodiesOverlap((Point A, Point B, double Yaw) a, string kindA, (Point A, Point B, double Yaw) b, string kindB)
    {
        var travelA = a.B - a.A; var travelB = b.B - b.A;
        if ((a.A + travelA * .5).Distance(b.A + travelB * .5) > (travelA.Length + travelB.Length) * .5 + 7) return false;
        return SweepsOverlap(Society.VehicleHull(a.A, a.Yaw, kindA), travelA, Society.VehicleHull(b.A, b.Yaw, kindB), travelB);
    }

    private static bool SweepsOverlap(BodyHull hullA, Point travelA, BodyHull hullB, Point travelB)
    {
        var separation = hullB.Center + travelB * .5 - hullA.Center - travelA * .5;
        static double Dot(Point p, Point q) => p.X * q.X + p.Z * q.Z;
        // Sweeps also need axes perpendicular to both paths. Keep all six
        // on the stack and skip the zero axis of a stationary vehicle.
        ReadOnlySpan<Point> axes = stackalloc Point[] { hullA.Forward, hullA.Side, hullB.Forward, hullB.Side,
            new Point(-travelA.Z, travelA.X).Normalized, new Point(-travelB.Z, travelB.X).Normalized };
        foreach (var axis in axes)
        {
            if (axis.Length < .001) continue;
            var extentA = hullA.Length * Math.Abs(Dot(hullA.Forward, axis)) + hullA.Width * Math.Abs(Dot(hullA.Side, axis)) +
                Math.Abs(Dot(travelA, axis)) * .5;
            var extentB = hullB.Length * Math.Abs(Dot(hullB.Forward, axis)) + hullB.Width * Math.Abs(Dot(hullB.Side, axis)) +
                Math.Abs(Dot(travelB, axis)) * .5;
            if (Math.Abs(Dot(separation, axis)) >= extentA + extentB + .05) return false;
        }
        return true;
    }

    internal bool ManeuverBlocksJunction(Car car, Stop stop)
    {
        var end = (car.TargetBay >= 0 || town.Recovery.SpecialArrival(car, stop)) && ReferenceEquals(car.Route.Stops[^1], stop)
            ? car.Route.Length : Math.Min(car.Route.Length, stop.ExitDistance ?? stop.Distance + 9);
        foreach (var other in town.Cars.Take(town.Traffic).Where(c => c != car && !c.Pending && c.Trip && c.ManeuverUntil > c.Distance))
            if (CorridorsOverlap(car, car.Distance, end, other, other.Distance, other.ManeuverUntil)) return true;
        return false;
    }
}
