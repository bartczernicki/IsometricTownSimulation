using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Layouts;
using IsometricTownSimulation.Residents;
using IsometricTownSimulation.Transportation.Recovery;
using IsometricTownSimulation.Transportation.Roads;
using IsometricTownSimulation.Transportation.Vehicles;

namespace IsometricTownSimulation;

public sealed partial class TownSimulation
{
    private static double JunctionEnd(Car car, Stop stop) =>
        Math.Min(car.Route.Length, stop.ExitDistance ?? stop.Distance + 9);

    // The slot records the latest grant and the pedestrian interval. Several
    // cars can now hold disjoint paths, so check every live grant in Passed.
    internal bool JunctionBlocked(Car car, Stop stop)
    {
        var node = stop.Node;
        if (!autonomous)
            return reservations.TryGetValue(node, out var slot) && slot.Car != car.Id && OccupiesIntersection(slot.Car, node);
        foreach (var other in NearbyCars(streets[node].Position, 18))
        {
            if (other == car || !OccupiesIntersection(other.Id, node)) continue;
            // Keep the entire junction clear for a coupled trailer.
            if (dispatch is { Stage: RecoveryStage.Towing } && (other.Id == Wrecker || car.Id == Wrecker)) return true;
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

    private static Stop? LocalTurn(Car car, int node) =>
        car.Route.Stops.FirstOrDefault(s => s.Node == node &&
            s.Distance < car.Distance + 16 && JunctionEnd(car, s) >= car.Distance);

    private static bool PedestrianSweep(Car car, Stop stop, Point from, Point to)
    {
        var pedestrian = new BodyHull(from, new(1, 0), new(0, 1), .35, .35);
        foreach (var run in car.Route.SweptRuns(car.Distance, JunctionEnd(car, stop)))
            if (SweepsOverlap(VehicleHull(run.A, run.Yaw, car.Kind), run.B - run.A, pedestrian, to - from))
                return true;
        return false;
    }

    private bool PedestrianConflict(Car car, Stop stop, Resident n)
    {
        if (car.Id == Wrecker && dispatch is { Stage: RecoveryStage.Towing }) return true;
        if (n.ReturningToCurb) return PedestrianSweep(car, stop, n.Position, walks[n.Node].Position);
        // Missing or changing destinations must not expose a walker mid-road.
        if (n.Path.Count == 0 || n.Path[0] / 4 != stop.Node || n.Path[0] == n.Node) return n.Crossing;
        var target = walks[n.Path[0]].Position;
        if (n.Activity == "recess") target = Recess.RecessCorner(n, target);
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
            if (!SignalAllows(first) ||
                TownLayout.HasStopSign(first.Node, first.EastWest) && car.StopTime < PostedStopSeconds) return false;
            end = car.Route.Stops.Count == 1 ? car.Route.Length : Math.Min(car.Route.Length, first.ExitDistance ?? first.Distance + 9);
            var hasSlot = reservations.TryGetValue(first.Node, out var slot);
            var occupied = JunctionBlocked(car, first);
            var pedestrianTurn = hasSlot && slot.VehiclesUntil <= elapsed && !occupied && slot.PedestriansUntil > elapsed;
            if (occupied || CrossingInUse(car, first, population, pedestrianTurn) ||
                !HasExitRoom(car, first) || OlderLaneWaiter(car, first)) return false;
        }
        if (elapsed < car.ManeuverRetry) return false;
        car.ManeuverRetry = elapsed + .25;
        foreach (var other in ActiveRoadUsers())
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
            else if (!car.Passed.Any(id => car.Position.Distance(streets[id].Position) < 9) &&
                other.Passed.Any(id => other.Position.Distance(streets[id].Position) < 9))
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
            reservations[first.Node] = (car.Id, elapsed + 12, elapsed + 12, elapsed + 12 + PedestrianAdmission);
        }
        return true;
    }

    private static bool CorridorHits(Car car, double start, double end, Point position, double yaw, string kind)
    {
        foreach (var run in car.Route.SweptRuns(start, end))
            if (SweptBodiesOverlap(run, car.Kind, (position, position, yaw), kind)) return true;
        return false;
    }

    private static bool CorridorsOverlap(Car a, double startA, double endA, Car b, double startB, double endB)
    {
        var otherRuns = b.Route.SweptRuns(startB, endB);
        foreach (var run in a.Route.SweptRuns(startA, endA))
            foreach (var other in otherRuns)
                if (SweptBodiesOverlap(run, a.Kind, other, b.Kind)) return true;
        return false;
    }

    private static bool SweptBodiesOverlap((Point A, Point B, double Yaw) a, string kindA, (Point A, Point B, double Yaw) b, string kindB)
    {
        var travelA = a.B - a.A; var travelB = b.B - b.A;
        if ((a.A + travelA * .5).Distance(b.A + travelB * .5) > (travelA.Length + travelB.Length) * .5 + 7) return false;
        return SweepsOverlap(VehicleHull(a.A, a.Yaw, kindA), travelA, VehicleHull(b.A, b.Yaw, kindB), travelB);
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

    private bool ManeuverBlocksJunction(Car car, Stop stop)
    {
        var end = (car.TargetBay >= 0 || SpecialArrival(car, stop)) && ReferenceEquals(car.Route.Stops[^1], stop)
            ? car.Route.Length : Math.Min(car.Route.Length, stop.ExitDistance ?? stop.Distance + 9);
        foreach (var other in cars.Take(traffic).Where(c => c != car && !c.Pending && c.Trip && c.ManeuverUntil > c.Distance))
            if (CorridorsOverlap(car, car.Distance, end, other, other.Distance, other.ManeuverUntil)) return true;
        return false;
    }
}
