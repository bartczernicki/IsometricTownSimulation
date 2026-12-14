using Americana.Simulation.Intelligence;

namespace Americana.Simulation;

public sealed partial record TownLayout
{
    public const double VisitorGateX = 100, VisitorRoadZ = 66;
    private static readonly GardenPoint[] Gates = [new(-VisitorGateX, VisitorRoadZ), new(VisitorGateX, VisitorRoadZ)];
    public IReadOnlyList<GardenPoint> VisitorGates => RoadZ.Length > 4 ? Gates : [];
}

public sealed partial class TownSimulation
{
    // Visitors have road identities but no home, resident owner, parking
    // allocation or cognitive vehicle record. Each slot can travel once at
    // a time. Its revision changes on re-entry, never while unloading.
    private const int ResidentFleetSize = 80, FirstVisitor = ResidentFleetSize, ThroughSlots = 2;
    private SeededRandom visitorRandom = null!;
    private double nextThroughTraffic;
    private bool quietRoads;

    // Approach westbound on the storefront side. The bed sits opposite
    // the entrance. The truck stays on asphalt with its wheels at the curb,
    // so followers queue briefly and both sidewalks stay open.
    private sealed record LoadingStop(string Site, Point Curb, int[] Approach, int[] Departure);
    private static readonly LoadingStop[] LoadingStops =
    [
        new("market", new(-9, 63.8), [31, 19, 18], [17, 16, 30]),
        new("diner", new(-2, 40.8), [31, 19, 18, 14], [13, 12, 16, 30]),
        new("tavern", new(-9.5, 87.8), [31, 19, 18, 22], [21, 20, 16, 30])
    ];
    private static readonly int[][] ThroughRoutes =
    [
        [31, 19, 18, 17, 16, 30],
        [31, 19, 18, 14, 13, 12, 16, 30],
        [31, 19, 18, 22, 21, 20, 16, 30]
    ];
    private readonly Car[] visitors = Enumerable.Range(0, ThroughSlots + LoadingStops.Length)
        .Select(i => new Car { Id = FirstVisitor + i, Kind = i < ThroughSlots ? "sedan" : "delivery", Pending = true })
        .ToArray();

    private static double RoadHalfWidth(double z) => z == TownLayout.VisitorRoadZ ? TownLayout.VisitorGateX : z == 43 ? TownLayout.OuterAvenue : RoadX[^1];
    private Car RoadUser(int id) => id < FirstVisitor ? cars[id] : id < FirstEngine ? visitors[id - FirstVisitor] : engines[id - FirstEngine];
    private IEnumerable<Car> ActiveVisitors() => visitors.Where(c => !c.Pending);
    private IEnumerable<Car> ActiveRoadUsers()
    {
        for (var i = 0; i < traffic; i++)
            if (!cars[i].Pending) yield return cars[i];
        foreach (var v in visitors)
            if (!v.Pending) yield return v;
        if (fire != null) foreach (var c in engines) yield return c;
    }

    private static string? DeliverySite(int carId)
    {
        var index = carId - FirstVisitor - ThroughSlots;
        return index >= 0 && index < LoadingStops.Length ? LoadingStops[index].Site : null;
    }

    private Car? DeliveryTruck(string site)
    {
        for (var i = ThroughSlots; i < visitors.Length; i++)
            if (!visitors[i].Pending && LoadingStops[i - ThroughSlots].Site == site) return visitors[i];
        return null;
    }
    private bool DeliveryAtCurb(string site) => DeliveryTruck(site) is { Parking: true };

    private bool TrySendDelivery(string site)
    {
        var slot = Array.FindIndex(LoadingStops, stop => stop.Site == site);
        if (slot < 0) return false;
        var truck = visitors[ThroughSlots + slot];
        if (!TryEnterTown(truck, -1)) return false;
        var stop = LoadingStops[slot];
        RouteVisitor(truck, stop.Approach, -1, stop.Curb);
        return true;
    }

    private bool SendDeliveryAway(string site)
    {
        if (DeliveryTruck(site) is not { Parking: true } truck) return false;
        RouteVisitor(truck, LoadingStops[truck.Id - FirstVisitor - ThroughSlots].Departure, -1);
        return true;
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
