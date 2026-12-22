using IsometricTownSimulation.Events.Scheduled;
using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Layouts;
using IsometricTownSimulation.Services.Delivery;
using IsometricTownSimulation.Transportation.Roads;
using IsometricTownSimulation.Transportation.Vehicles;

namespace IsometricTownSimulation;

public sealed partial class TownSimulation
{
    // Visitors have road identities but no home, resident owner, parking
    // allocation or cognitive vehicle record. Each slot can travel once at
    // a time. Its revision changes on re-entry, never while unloading.
    private const int ResidentFleetSize = 80, ThroughSlots = 2;
    internal const int FirstVisitor = ResidentFleetSize;
    internal static int FirstEngine => FirstVisitor + ThroughSlots + TownLayout.LoadingStops.Length;
    private SeededRandom visitorRandom = null!;
    private double nextThroughTraffic;
    private bool quietRoads;
    private static readonly int[][] ThroughRoutes =
    [
        [31, 19, 18, 17, 16, 30],
        [31, 19, 18, 14, 13, 12, 16, 30],
        [31, 19, 18, 22, 21, 20, 16, 30]
    ];
    private readonly Car[] visitors = Enumerable.Range(0, ThroughSlots + TownLayout.LoadingStops.Length)
        .Select(i => new Car { Id = FirstVisitor + i, Kind = i < ThroughSlots ? "sedan" : "delivery", Pending = true })
        .ToArray();

    private static double RoadHalfWidth(double z) => z == TownLayout.VisitorRoadZ ? TownLayout.VisitorGateX : z == 43 ? TownLayout.OuterAvenue : RoadX[^1];
    private Car RoadUser(int id) => id < FirstVisitor ? cars[id] : id < FirstEngine ? visitors[id - FirstVisitor] : incidents.Fire.Engines[id - FirstEngine];
    private IEnumerable<Car> ActiveVisitors() => visitors.Where(c => !c.Pending);
    private IEnumerable<Car> ActiveRoadUsers()
    {
        for (var i = 0; i < traffic; i++)
            if (!cars[i].Pending) yield return cars[i];
        foreach (var v in visitors)
            if (!v.Pending) yield return v;
        if (incidents.Fire.Current != null) foreach (var c in incidents.Fire.Engines) yield return c;
    }

    private VisitorPose[] VisitorSnapshot()
    {
        if (!visitors.Any(c => !c.Pending)) return [];
        return ActiveVisitors().Select(c =>
        {
            var site = DeliverySite(c.Id);
            var drop = site == null ? null : deliveries.Find(site);
            var driver = drop is { Stage: > DropStage.Inbound and < DropStage.Outbound }
                ? new SupplierPose(drop.Owner, drop.Position.X, drop.Position.Z, drop.Yaw, drop.Stage.ToString(),
                    drop.Progress, drop.Phase, drop.Reception, drop.Door.X, drop.Door.Z) : null;
            return new VisitorPose(c.Id, c.Kind, c.Revision, c.Position.X, c.Position.Z, c.Yaw, c.Velocity,
                c.Status, site, drop?.Cargo ?? 0, driver, drop?.Total ?? 0);
        }).ToArray();
    }

    private static string? DeliverySite(int carId)
    {
        var index = carId - FirstVisitor - ThroughSlots;
        return index >= 0 && index < TownLayout.LoadingStops.Length ? TownLayout.LoadingStops[index].Site : null;
    }

    internal Car? DeliveryTruck(string site)
    {
        for (var i = ThroughSlots; i < visitors.Length; i++)
            if (!visitors[i].Pending && TownLayout.LoadingStops[i - ThroughSlots].Site == site) return visitors[i];
        return null;
    }
    internal bool DeliveryAtCurb(string site) => DeliveryTruck(site) is { Parking: true };

    internal bool TrySendDelivery(string site)
    {
        var slot = Array.FindIndex(TownLayout.LoadingStops, stop => stop.Site == site);
        if (slot < 0) return false;
        var truck = visitors[ThroughSlots + slot];
        if (!TryEnterTown(truck, -1)) return false;
        var stop = TownLayout.LoadingStops[slot];
        RouteVisitor(truck, stop.Approach, -1, stop.Curb);
        return true;
    }

    internal bool SendDeliveryAway(string site)
    {
        if (DeliveryTruck(site) is not { Parking: true } truck) return false;
        RouteVisitor(truck, TownLayout.LoadingStops[truck.Id - FirstVisitor - ThroughSlots].Departure, -1);
        return true;
    }

    private void ResetOutsideTraffic()
    {
        ResetVisitors();
        deliveries.Reset();
    }

    private void ResetVisitors()
    {
        foreach (var v in visitors)
        {
            v.Pending = true;
            v.Trip = v.Parking = false;
            v.Passed.Clear();
        }
        foreach (var node in reservations.Where(r => r.Value.Car >= FirstVisitor).Select(r => r.Key).ToArray())
            reservations.Remove(node);
        nextThroughTraffic = 0;
    }

    private void StepThroughTraffic()
    {
        if (traffic == 0) return;
        var night = ClockHour is >= 22 or < 6;
        if (nextThroughTraffic == 0 || quietRoads != night)
        {
            quietRoads = night;
            ScheduleTraffic();
        }
        if (elapsed < nextThroughTraffic) return;
        var count = visitorRandom.Next() < .5 ? 1 : 2;
        var direction = visitorRandom.Next() < .5 ? 1 : -1;
        var entered = 0;
        for (var i = 0; i < ThroughSlots && entered < count; i++)
        {
            var car = visitors[i];
            if (!car.Pending) continue;
            if (!TryEnterTown(car, direction))
            {
                if (entered > 0) break;
                direction = -direction;
                if (!TryEnterTown(car, direction)) break;
            }
            var path = ThroughRoutes[(int)(visitorRandom.Next() * ThroughRoutes.Length)];
            RouteVisitor(car, direction == -1 ? path : path.Reverse().ToArray(), direction);
            direction = -direction;
            entered++;
        }
        // Defer a blocked arrival rather than replacing a car still on screen.
        if (entered == 0) nextThroughTraffic = elapsed + 2;
        else ScheduleTraffic();

        void ScheduleTraffic() =>
            nextThroughTraffic = elapsed + (night ? visitorRandom.Between(3, 4) : visitorRandom.Between(1, 2)) / TownHoursPerSecond;
    }

    private bool TryEnterTown(Car car, int direction)
    {
        if (traffic == 0 || !car.Pending) return false;
        var position = new Point(-direction * TownLayout.VisitorGateX, TownLayout.VisitorRoadZ + direction * LaneOffset);
        foreach (var other in visitors)
            if (!other.Pending && Math.Abs(position.Z - other.Position.Z) < 2.5 && Math.Abs(position.X - other.Position.X) < 8)
                return false;
        car.Pending = false;
        car.Revision++;
        car.Position = position;
        car.Yaw = direction * Math.PI / 2;
        car.Cruise = car.Kind == "delivery" ? 3.8 : visitorRandom.Between(3.5, 4.5);
        car.Velocity = car.Cruise;
        return true;
    }

    private void RouteVisitor(Car car, int[] junctions, int direction, Point? curb = null)
    {
        var route = new Route();
        route.Add(car.Position);
        var across = new Point(direction, 0);
        var laneOffset = new Point(0, direction * LaneOffset);
        if (car.Parking)
        {
            var merge = new Point(car.Position.X + direction * 4, streets[junctions[0]].Position.Z) + laneOffset;
            AddCurve(route, car.Position, car.Position + across * 1.4, merge - across * 1.4, merge);
        }
        var heading = across;
        for (var i = 0; i < junctions.Length; i++)
        {
            var node = junctions[i];
            var next = i + 1 == junctions.Length ? across :
                (streets[junctions[i + 1]].Position - streets[node].Position).Normalized;
            AddJunction(route, car, node, heading, next, i == 0);
            heading = next;
        }
        car.ParkingStart = double.MaxValue;
        if (curb is { } stop)
        {
            var approach = new Point(stop.X - direction * 5, streets[junctions[^1]].Position.Z) + laneOffset;
            route.Add(approach);
            car.ParkingStart = route.Length;
            AddCurve(route, approach, approach + across * 1.6, stop - across * 1.6, stop);
        }
        else route.Add(new Point(direction * TownLayout.VisitorGateX, TownLayout.VisitorRoadZ) + laneOffset);
        car.Parking = false;
        car.Trip = true;
        car.Distance = car.StopTime = car.Turn = 0;
        car.Passed.Clear();
        car.Route = route;
        car.Status = curb.HasValue ? "Bringing a delivery into town" : "Driving through Maplewood";
    }

    private void StepVisitors(double dt)
    {
        foreach (var car in visitors)
        {
            if (car.Pending || !car.Trip) continue;
            // Routes only visit each node once. Hold the normal reservation
            // until the vehicle clears the junction, just as a resident does.
            MoveCar(car, dt, population);
            if (car.Trip) continue;
            car.Passed.Clear();
            if (car.ParkingStart < car.Route.Length)
            {
                car.Parking = true;
                car.Status = "Unloading at the curb";
            }
            else car.Pending = true;
        }
    }
}
