using IsometricTownSimulation.Events.Scheduled;
using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Layouts;
using IsometricTownSimulation.Residents;
using IsometricTownSimulation.Services.Delivery;
using IsometricTownSimulation.Transportation.Parking;
using IsometricTownSimulation.Transportation.Roads;
using static IsometricTownSimulation.TownSimulation;

namespace IsometricTownSimulation.Transportation.Vehicles;

/// <summary>
/// Routes through traffic and delivery vehicles between gateways, loading stops, and the road network.
/// </summary>
internal sealed class Visitors(TownSimulation town)
{
    // Visitors have road identities but no home, resident owner, parking
    // allocation or cognitive vehicle record. Each slot can travel once at
    // a time. Its revision changes on re-entry, never while unloading.
    internal const int ThroughSlots = 2;
    internal const int FirstVisitor = TownSetupOptions.MaxTraffic;
    internal static int FirstEngine => FirstVisitor + ThroughSlots + TownLayout.LoadingStops.Length;
    private SeededRandom visitorRandom = null!;
    private int townSeed;
    private double nextThroughTraffic;
    private bool quietRoads;
    internal bool ClockSeekPending { get; private set; }
    internal static IReadOnlyList<IReadOnlyList<int>> ThroughRoutes { get; } =
    [
        [31, 19, 18, 17, 16, 30],
        [31, 19, 18, 14, 13, 12, 16, 30],
        [31, 19, 18, 22, 21, 20, 16, 30]
    ];
    private readonly Car[] visitors = Enumerable.Range(0, ThroughSlots + TownLayout.LoadingStops.Length)
        .Select(i => new Car { Id = FirstVisitor + i, Kind = i < ThroughSlots ? "sedan" : "delivery", Pending = true })
        .ToArray();

    internal IReadOnlyList<Car> Vehicles => visitors;

    internal void Initialize(int seed)
    {
        townSeed = seed;
        visitorRandom = new(SeededRandom.Derive(seed, 607_000));
    }

    internal static double RoadHalfWidth(double z) => z == TownLayout.VisitorRoadZ ? TownLayout.VisitorGateX : z == 43 ? TownLayout.OuterAvenue : RoadColumns[^1];

    /// <summary>Resolves an ID in the shared vehicle numbering scheme used by junction reservations.</summary>
    /// <param name="id">A valid road user ID from the resident, visitor or fire engine fleet.</param>
    /// <returns>The vehicle assigned to that ID, regardless of whether it is active.</returns>
    internal Car RoadUser(int id) => id < FirstVisitor ? town.Cars[id] : id < FirstEngine ? visitors[id - FirstVisitor] : town.Events.Incidents.Fire.Engines[id - FirstEngine];
    internal IEnumerable<Car> ActiveVisitors() => visitors.Where(c => !c.Pending);

    /// <summary>Combines road users from all fleets for clearance and conflict checks.</summary>
    /// <returns>Active resident vehicles, visiting traffic and the engines assigned to a current fire.</returns>
    internal IEnumerable<Car> ActiveRoadUsers()
    {
        for (var i = 0; i < town.Traffic; i++)
            if (!town.Cars[i].Pending) yield return town.Cars[i];
        foreach (var v in visitors)
            if (!v.Pending) yield return v;
        if (town.Events.Incidents.Fire.Current != null) foreach (var c in town.Events.Incidents.Fire.Engines) yield return c;
    }

    /// <summary>Captures each active visitor's movement and the cargo and driver of a delivery in progress.</summary>
    /// <returns>Visitor poses with a supplier pose while the driver is at the delivery site.</returns>
    internal VisitorPose[] VisitorSnapshot()
    {
        if (!visitors.Any(c => !c.Pending)) return [];
        return ActiveVisitors().Select(c =>
        {
            var site = DeliverySite(c.Id);
            var drop = site == null ? null : town.Scheduled.Deliveries.Find(site);
            var driver = drop is { Stage: > DropStage.Inbound and < DropStage.Outbound }
                ? new SupplierPose(drop.Owner, drop.Position.X, drop.Position.Z, drop.Yaw, drop.Stage.ToString(),
                    drop.Progress, drop.Phase, drop.Reception, drop.Door.X, drop.Door.Z) : null;
            return new VisitorPose(c.Id, c.Kind, c.Revision, c.Position.X, c.Position.Z, c.Yaw, c.Velocity,
                c.Status, site, drop?.Cargo ?? 0, driver, drop?.Total ?? 0);
        }).ToArray();
    }

    internal static string? DeliverySite(int carId)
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

    /// <summary>Admits the site's assigned truck at the gate and starts its route to the loading curb.</summary>
    /// <param name="site">The site identifier of the scheduled delivery.</param>
    /// <returns><see langword="true"/> if the site is known and the truck entered town.</returns>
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

    /// <summary>Starts the site's parked truck on its departure route to the edge of town.</summary>
    /// <param name="site">The site identifier whose delivery is complete.</param>
    /// <returns><see langword="true"/> if a truck was parked there and started its departure.</returns>
    internal bool SendDeliveryAway(string site)
    {
        if (DeliveryTruck(site) is not { Parking: true } truck) return false;
        RouteVisitor(truck, TownLayout.LoadingStops[truck.Id - FirstVisitor - ThroughSlots].Departure, -1);
        return true;
    }

    /// <summary>Clears visiting vehicles, their junction reservations and scheduled delivery state.</summary>
    /// <param name="clockSeek">Whether to rebuild traffic at the edited hour after local vehicles are placed.</param>
    internal void ResetOutsideTraffic(bool clockSeek = false)
    {
        ClockSeekPending = clockSeek;
        ResetVisitors();
        town.Scheduled.Deliveries.Reset();
    }

    /// <summary>
    /// Withdraws visiting vehicles, releases their junction reservations, and resets the arrival timer.
    /// </summary>
    private void ResetVisitors()
    {
        foreach (var v in visitors)
        {
            v.Pending = true;
            v.Trip = v.Parking = false;
            v.Passed.Clear();
        }
        foreach (var node in town.Reservations.Where(r => r.Value.Car >= FirstVisitor && r.Value.Car < FirstEngine).Select(r => r.Key).ToArray())
            town.ReleaseIntersection(node);
        nextThroughTraffic = 0;
    }

    /// <summary>
    /// A daytime seek lands between arrivals. Resume one through journey
    /// mid-block after local vehicles have parked, using its gate if busy.
    /// </summary>
    internal void RestoreThroughTraffic()
    {
        ClockSeekPending = false;
        if (town.Traffic == 0 || town.ClockHour is < 6 or >= 22) return;
        // Repeated scrubbing uses the same route for an hour without consuming
        // the random stream for subsequent arrivals.
        var random = new SeededRandom(SeededRandom.Derive(townSeed, 607_001 + (int)town.ClockHour));
        var direction = random.Next() < .5 ? 1 : -1;
        var car = visitors[0];
        if (!TryEnterTown(car, direction, random)) return;
        var path = ThroughRoutes[(int)(random.Next() * ThroughRoutes.Count)];
        RouteVisitor(car, direction == -1 ? path : path.Reverse().ToArray(), direction);
        var stops = car.Route.Stops;
        foreach (var i in Enumerable.Range(1, stops.Count - 1).OrderBy(i => Math.Abs(i - stops.Count / 2)))
        {
            var distance = (stops[i - 1].Distance + stops[i].Distance) / 2;
            var pose = car.Route.At(distance);
            if (!town.CanPlaceCar(car, pose.Position, town.Traffic, town.Population) ||
                !ParkingManager.ClearOfBuildings(pose.Position, pose.Position, pose.Yaw, car.Kind)) continue;
            car.Distance = distance;
            car.Position = pose.Position;
            car.Yaw = pose.Yaw;
            for (var j = 0; j < i; j++) car.Passed.Add(stops[j].Node);
            break;
        }
    }

    /// <summary>
    /// Schedules arrivals at day or night intervals and attempts to admit one or two
    /// through cars when due. A blocked arrival is retried after a short delay.
    /// </summary>
    internal void StepThroughTraffic()
    {
        if (town.Traffic == 0) return;
        var night = town.ClockHour is >= 22 or < 6;
        if (nextThroughTraffic == 0 || quietRoads != night)
        {
            quietRoads = night;
            ScheduleTraffic();
        }
        if (town.Elapsed < nextThroughTraffic) return;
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
            var path = ThroughRoutes[(int)(visitorRandom.Next() * ThroughRoutes.Count)];
            RouteVisitor(car, direction == -1 ? path : path.Reverse().ToArray(), direction);
            direction = -direction;
            entered++;
        }
        // Defer a blocked arrival rather than replacing a car still on screen.
        if (entered == 0) nextThroughTraffic = town.Elapsed + 2;
        else ScheduleTraffic();

        void ScheduleTraffic() =>
            nextThroughTraffic = town.Elapsed + (night ? visitorRandom.Between(3, 4) : visitorRandom.Between(1, 2)) / TownHoursPerSecond;
    }

    /// <summary>Activates an unused visitor slot at a clear gate and sets the vehicle's heading and speed.</summary>
    /// <param name="car">The pending visitor or delivery vehicle.</param>
    /// <param name="direction">The direction of motion along X, +1 from the west or -1 from the east.</param>
    /// <param name="random">Optional independent speed draw for clock reconstruction.</param>
    /// <returns><see langword="true"/> if traffic is enabled and the vehicle was placed at the gate.</returns>
    internal bool TryEnterTown(Car car, int direction, SeededRandom? random = null)
    {
        if (town.Traffic == 0 || !car.Pending) return false;
        var position = new Point(-direction * TownLayout.VisitorGateX, TownLayout.VisitorRoadZ + direction * ParkingManager.LaneOffset);
        foreach (var other in visitors)
            if (!other.Pending && Math.Abs(position.Z - other.Position.Z) < 2.5 && Math.Abs(position.X - other.Position.X) < 8)
                return false;
        car.Pending = false;
        car.Revision++;
        car.Position = position;
        car.Yaw = direction * Math.PI / 2;
        car.Cruise = car.Kind == "delivery" ? 3.8 : (random ?? visitorRandom).Between(3.5, 4.5);
        car.Velocity = car.Cruise;
        return true;
    }

    /// <summary>
    /// Builds a route from a gate or loading curb through the specified junctions,
    /// then starts the trip with fresh stop and turn state.
    /// </summary>
    /// <param name="car">The visiting vehicle at the start of its journey.</param>
    /// <param name="junctions">The ordered street node IDs to traverse.</param>
    /// <param name="direction">The X direction for the outer segments, +1 eastbound or -1 westbound.</param>
    /// <param name="curb">The loading position for an inbound delivery, or <see langword="null"/> to finish at a town gate.</param>
    internal void RouteVisitor(Car car, IReadOnlyList<int> junctions, int direction, Point? curb = null)
    {
        var route = new Route();
        route.Add(car.Position);
        var across = new Point(direction, 0);
        var laneOffset = new Point(0, direction * ParkingManager.LaneOffset);
        if (car.Parking)
        {
            var merge = new Point(car.Position.X + direction * 4, town.Streets[junctions[0]].Position.Z) + laneOffset;
            Society.AddCurve(route, car.Position, car.Position + across * 1.4, merge - across * 1.4, merge);
        }
        var heading = across;
        for (var i = 0; i < junctions.Count; i++)
        {
            var node = junctions[i];
            var next = i + 1 == junctions.Count ? across :
                (town.Streets[junctions[i + 1]].Position - town.Streets[node].Position).Normalized;
            town.Society.AddJunction(route, car, node, heading, next, i == 0);
            heading = next;
        }
        car.ParkingStart = double.MaxValue;
        if (curb is { } stop)
        {
            var approach = new Point(stop.X - direction * 5, town.Streets[junctions[^1]].Position.Z) + laneOffset;
            route.Add(approach);
            car.ParkingStart = route.Length;
            Society.AddCurve(route, approach, approach + across * 1.6, stop - across * 1.6, stop);
        }
        else route.Add(new Point(direction * TownLayout.VisitorGateX, TownLayout.VisitorRoadZ) + laneOffset);
        car.Parking = false;
        car.Trip = true;
        car.Distance = car.StopTime = car.Turn = 0;
        car.Passed.Clear();
        car.Route = route;
        car.Status = curb.HasValue ? "Bringing a delivery into town" : "Driving through Maplewood";
    }

    /// <summary>
    /// Advances active visitors using the shared traffic rules, parking deliveries
    /// at their loading stops and freeing slots for vehicles that leave town.
    /// </summary>
    /// <param name="dt">The duration of this traffic step in simulation seconds.</param>
    internal void Step(double dt)
    {
        foreach (var car in visitors)
        {
            if (car.Pending || !car.Trip) continue;
            // Routes only visit each node once. Hold the normal reservation
            // until the vehicle clears the junction, just as a resident does.
            town.MoveCar(car, dt, town.Population);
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
