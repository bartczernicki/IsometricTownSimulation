using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Layouts;
using IsometricTownSimulation.Residents;
using IsometricTownSimulation.Snapshots;
using IsometricTownSimulation.Transportation.Recovery;
using IsometricTownSimulation.Transportation.Roads;
using IsometricTownSimulation.Transportation.Vehicles;

namespace IsometricTownSimulation;

/// <summary>
/// Advances the town clock, residents, vehicles, and events, and produces snapshots for the renderer.
/// Feature files share this class so they can coordinate changes to the same simulation state.
/// </summary>
public sealed partial class TownSimulation
{
    internal const double StartHour = 6;
    internal const string StartWeather = "windy";
    internal const bool StartDayCycle = true;

    // Both browser hosts start the same way. A saved hour or a seed switch
    // can replace this opening before the first snapshot is requested.
    internal static TownSimulation CreateGame(int seed, bool worker = false) => new(seed, true)
    {
        hour = StartHour, dayCycle = StartDayCycle, manualTimeChange = true,
        openingMorning = true, ThrottleWorkerDebug = worker
    };

    private readonly Random random;
    private readonly List<Node> streets = [];
    private readonly List<Node> walks = [];
    private readonly List<Car> cars = [];
    private readonly List<Resident> neighbors = [];
    private readonly List<int> mailboxNodes = [];
    private readonly Dictionary<int, (int Car, double Until, double VehiclesUntil, double PedestriansUntil)> reservations = [];
    private double elapsed;
    private double hour = 15.5;
    private double speed = 1;
    private bool paused;
    private bool dayCycle;
    private int traffic = 16;
    private int lastTraffic = 16;
    private int lastPopulation = 56;
    private int population = 56;
    private string weather = StartWeather;
    private const double StopGap = 8;
    private const double PostedStopSeconds = .25;
    private const double PedestrianAdmission = 3;
    private static readonly double[] RoadX = [-47, -20, 20, 47];
    private readonly double[] RoadZ;
    internal int StreetCornerCount => streets.Count * 4;
    private readonly bool[] crosswalks;
    private readonly CrossingArm[] sidewalkEnds = [];
    public TownLayout Layout => new(RoadX, RoadZ) { ParkingBays = parkingSites, ServiceBays = serviceSites, BikeRacks = bikeRacks, SidewalkEnds = sidewalkEnds };

    private bool IsCrosswalk(int from, int to)
    {
        if (from == to || from >= StreetCornerCount || from / 4 != to / 4) return false;
        // Edges run clockwise. The last one joins corner 3 to corner 0.
        return crosswalks[Math.Abs(from - to) == 3 ? Math.Max(from, to) : Math.Min(from, to)];
    }
    private static readonly string[] Names = ["Arthur", "Eleanor", "Walter", "Dorothy", "Henry", "Margaret", "George", "Ruth", "Edward", "Betty", "Frank", "Alice", "James", "Helen", "William", "Clara", "Robert", "Mary", "Thomas", "Florence", "Charles", "Virginia", "Joseph", "Frances"];
    private static readonly string[] Surnames = ["Miller", "Bennett", "Harris", "Wilson", "Cooper", "Anderson", "Whitman", "Ellis", "Parker", "Sullivan"];
    private static readonly string[] Roles = ["newsboy", "sweeper", "mechanic", "officer", "gardener", "seated", "seated", "hopscotch", "chase", "chase", "dogowner", "postal"];
    private static readonly Point[] Workplaces = [new(-12, 26.8), new(-25.5, 10.5), new(38, 35), new(-14.6, 15), new(10.5, 10.5), new(-12, 38.5), new(-11, 39.6), new(25.4, 4), new(9, 7), new(11, 7), new(-14.7, -14.7), new(14.8, -27)];

    public TownSimulation(int seed = 1946, bool autonomous = false)
    {
        fight = new(this);
        arrest = new(this);
        breakdowns = new(this);
        gatherings = new(this);
        incidents = new(this, seed);
        random = new(seed);
        Recess = new(this);
        school = new(this);
        band = new(this);
        bijou = new(this);
        shopHours = new(this);
        victoryGarden = new(this);
        meals = new(this);
        mail = new(this);
        deliveries = new(this, seed);
        lastCall = new(this, seed);
        nightlife = new(this);
        Program = new(this, bijou, meals);
        this.autonomous = autonomous;
        RoadZ = autonomous ? TownLayout.DistrictRows : TownLayout.OriginalRows;
        if (autonomous) { traffic = lastTraffic = 60; population = lastPopulation = 240; }
        for (var z = 0; z < RoadZ.Length; z++) for (var x = 0; x < 4; x++) streets.Add(new(streets.Count, new(RoadX[x], RoadZ[z])));
        for (var z = 0; z < RoadZ.Length; z++) for (var x = 0; x < 4; x++)
        {
            var id = z * 4 + x;
            if (x < 3) Connect(streets, id, id + 1);
            if (z < RoadZ.Length - 1) Connect(streets, id, id + 4);
        }
        if (autonomous)
        {
            // Append the two loops without renumbering the old routes.
            foreach (var p in Layout.Extensions) streets.Add(new(streets.Count, new(p.X, p.Z)));
            Connect(streets, 28, 12); Connect(streets, 15, 29);
            Connect(streets, 30, 16); Connect(streets, 19, 31);
            Connect(streets, 28, 30); Connect(streets, 29, 31);
        }
        // Only an arm with a road can be a crosswalk. A sidewalk wrapping
        // around the end of a street needs no pedestrian or car reservation.
        crosswalks = new bool[StreetCornerCount];
        var ends = new List<CrossingArm>();
        var omitted = Layout.RemovedCrossings;
        foreach (var node in streets)
        {
            const double sidewalk = TownLayout.SidewalkOffset;
            foreach (var offset in new[] { new Point(-sidewalk, -sidewalk), new Point(sidewalk, -sidewalk), new Point(sidewalk, sidewalk), new Point(-sidewalk, sidewalk) })
                walks.Add(new(walks.Count, node.Position + offset));
            var first = node.Id * 4;
            foreach (var next in node.Edges)
            {
                var delta = streets[next].Position - node.Position;
                crosswalks[first + (delta.Z < 0 ? 0 : delta.X > 0 ? 1 : delta.Z > 0 ? 2 : 3)] = true;
            }
            // The two tunnel roads extend beyond the last navigation node.
            if (node.Position.Z == TownLayout.VisitorRoadZ && Math.Abs(node.Position.X) == TownLayout.OuterAvenue)
                crosswalks[first + (node.Position.X > 0 ? 1 : 3)] = true;
            for (var k = 0; k < 4; k++)
            {
                var arm = new CrossingArm(node.Id, k);
                if (omitted.Contains(arm)) { crosswalks[first + k] = false; continue; }
                // The classic 4×4 simulation still has four crossings per junction.
                if (!autonomous) crosswalks[first + k] = true;
                else if (!crosswalks[first + k]) ends.Add(arm);
                Connect(walks, first + k, first + (k + 1) % 4);
            }
        }
        sidewalkEnds = ends.ToArray();
        foreach (var from in streets) foreach (var to in from.Edges)
        {
            int a = from.Id * 4, b = to * 4;
            if (streets[to].Position.X > from.Position.X)
            { Connect(walks, a + 1, b); Connect(walks, a + 2, b + 3); }
            if (streets[to].Position.Z > from.Position.Z)
            { Connect(walks, a + 3, b); Connect(walks, a + 2, b + 1); }
        }
        // Entrances are connected to nearby pavement: shoppers really leave the sidewalk.
        foreach (var (p, outward) in new[]
        {
            (new Point(-28.05, -13), new Point(1, 0)), (new Point(-28.05, -3), new Point(1, 0)), (new Point(-28.05, 7), new Point(1, 0)),
            (new Point(-6.933, -26.9), new Point(0, 1)), (new Point(3.067, -26.9), new Point(0, 1)), (new Point(13.067, -26.9), new Point(0, 1)),
            (new Point(13, 37.1), new Point(0, 1)), (new Point(-.5, autonomous ? 34.9 : 37.5), new Point(0, 1)), (new Point(-33, 37.85), new Point(0, 1)),
            (new Point(33, 33.4), new Point(0, 1))
        })
        {
            if (!autonomous && p.X == 33) continue;
            var nearest = walks.Take(StreetCornerCount).MinBy(n => n.Position.Distance(p))!;
            var approach = Math.Abs(outward.X) > .5 ? new Point(nearest.Position.X, p.Z) : new Point(p.X, nearest.Position.Z);
            var approachId = walks.Count; walks.Add(new(approachId, approach));
            var vertical = Math.Abs(outward.X) > .5;
            var pavement = walks.Take(StreetCornerCount).Where(n => vertical ? Math.Abs(n.Position.X - approach.X) < .01 : Math.Abs(n.Position.Z - approach.Z) < .01).ToArray();
            double Coordinate(Node n) => vertical ? n.Position.Z : n.Position.X;
            var coordinate = vertical ? approach.Z : approach.X;
            var before = pavement.Where(n => Coordinate(n) <= coordinate).MaxBy(Coordinate);
            var after = pavement.Where(n => Coordinate(n) >= coordinate).MinBy(Coordinate);
            if (before is null || after is null || (before != after && (!before.Edges.Contains(after.Id) || before.Id / 4 == after.Id / 4))) throw new InvalidOperationException("A storefront entrance must join its own sidewalk block.");
            Connect(walks, before.Id, approachId); if (after != before) Connect(walks, after.Id, approachId);
            walks.Add(new(walks.Count, p, true) { Outward = outward }); Connect(walks, approachId, walks.Count - 1);
        }
        // The square has its own garden paths, linked to all four sidewalk approaches.
        foreach (var p in new[] { new Point(-12, -12), new Point(0, -12), new Point(12, -12), new Point(-12, 0), new Point(0, 0), new Point(12, 0), new Point(-12, 12), new Point(0, 12), new Point(12, 12) })
            walks.Add(new(walks.Count, p));
        var parkStart = walks.Count - 9;
        for (var z = 0; z < 3; z++) for (var x = 0; x < 3; x++)
        {
            var id = parkStart + z * 3 + x;
            if (x < 2) Connect(walks, id, id + 1);
            if (z < 2) Connect(walks, id, id + 3);
        }
        foreach (var id in new[] { 0, 2, 6, 8 })
        {
            var p = walks[parkStart + id].Position;
            var nearest = walks.Take(StreetCornerCount).MinBy(n => n.Position.Distance(p))!;
            Connect(walks, nearest.Id, parkStart + id);
        }
        var platform = new Point(-33, -47.5);
        var platformApproach = walks.Take(StreetCornerCount).MinBy(n => n.Position.Distance(platform))!;
        walks.Add(new(walks.Count, platform)); Connect(walks, platformApproach.Id, walks.Count - 1);
        foreach (var mailbox in new[] { new Point(25.7, -8), new Point(25.7, 12), new Point(25.7, -31), new Point(autonomous ? -8.2 : -12, -27.1), new Point(12, 37.8), new Point(autonomous ? -27.9 : -25.5, 12) })
        {
            var position = mailbox + new Point(0, .95);
            var pavement = walks.Take(StreetCornerCount).MinBy(n => n.Position.Distance(position))!;
            walks.Add(new(walks.Count, position) { Mailbox = true }); Connect(walks, pavement.Id, walks.Count - 1);
            mailboxNodes.Add(walks.Count - 1);
        }
        for (var i = 0; i < (autonomous ? ResidentFleetSize : 24); i++)
        {
            var car = new Car { Id = i, Node = random.Next(streets.Count), Cruise = 2.9 + random.NextDouble() * 1.7, NextPark = 35 + i * 9, Kind = i == 0 ? "taxi" : i == 1 ? "police" : i == 2 && !autonomous ? "fire" : i % 6 == 3 ? "delivery" : i % 7 == 5 ? "bicycle" : "sedan" };
            PlanCar(car);
            var placed = false;
            for (var attempt = 0; attempt < 40 + Math.Ceiling(car.Route.Length * 2); attempt++)
            {
                car.Distance = attempt < 40 ? car.Route.Length * random.NextDouble() : (attempt - 40) * .5;
                var pose = car.Route.At(car.Distance); car.Position = pose.Position; car.Yaw = pose.Yaw;
                if (CanPlaceCar(car, car.Position, cars.Count, 0)) { placed = true; break; }
            }
            if (!placed && !autonomous) throw new InvalidOperationException($"No safe mid-block starting position is available for vehicle {car.Id}.");
            car.Pending = !placed;
            foreach (var stop in car.Route.Stops.Where(s => s.Distance < car.Distance + StopGap)) car.Passed.Add(stop.Node);
            cars.Add(car);
        }
        for (var i = 0; i < (autonomous ? 300 : 72); i++)
        {
            var node = random.Next(StreetCornerCount);
            var neighbor = new Resident { Id = i, Name = $"{Names[i % Names.Length]} {Surnames[i / 7 % Surnames.Length]}", Role = i < Roles.Length ? Roles[i] : i % 15 == 0 ? "postal" : "walker", Node = node, Position = walks[node].Position, Pace = .65 + random.NextDouble() * .45, Phase = random.NextDouble() * 20, Female = i % 2 == 1, Wait = random.NextDouble() * 5 };
            if (i < Workplaces.Length && i != 10 && i != 11) neighbor.Position = Workplaces[i];
            if (i == 0) neighbor.Name = "Billy Parker";
            if (i == 1) neighbor.Name = "Rose Sullivan";
            if (i == 2) neighbor.Name = "Ed Miller";
            if (i == 3) neighbor.Name = "Officer Thomas Cooper";
            if (i == 4) neighbor.Name = "Mrs. Clara Bennett";
            if (i == 4) neighbor.Female = true;
            neighbor.DeliveryIndex = i % mailboxNodes.Count;
            if (i is 7 or 8 or 9) neighbor.Name = new[] { "Annie", "Tommy", "Joey" }[i - 7];
            neighbors.Add(neighbor);
        }
        if (autonomous)
        {
            walks[parkStart + 4].Position = new(4, 4);
            foreach (var side in new[] { 3, 5 })
            {
                var node = parkStart + side;
                walks[node].Edges.Remove(parkStart + 4); walks[parkStart + 4].Edges.Remove(node);
                walks.Add(new(walks.Count, new(side == 3 ? -12 : 12, 4)));
                Connect(walks, node, walks.Count - 1); Connect(walks, walks.Count - 1, parkStart + 4);
            }
            InitializeSociety(seed);
        }
    }

    public void Configure(string key, object value)
    {
        switch (key)
        {
            case BarClosing when autonomous:
                if (lastCall.Planned && (ClosingWindow(ClockHour) || ClosingCrowdAtDoor))
                {
                    if (ClockHour == BarCloseHour) break;
                    hour = BarCloseHour;
                }
                else
                {
                    if (ClockHour != BarCloseHour) SeekClock(BarCloseHour, preserveTrips: true);
                    closingSeek = true;
                }
                dayChanged = true;
                break;
            case "time":
                closingSeek = false;
                SeekClock(Convert.ToDouble(value));
                break;
            case "speed": speed = Math.Clamp(Convert.ToDouble(value), .5, 4); break;
            case "paused": paused = Convert.ToBoolean(value); break;
            case "dayCycle": dayCycle = Convert.ToBoolean(value); dayChanged = true; break;
            case "traffic":
                traffic = Math.Clamp(Convert.ToInt32(value), 0, cars.Count);
                if (autonomous && traffic == 0) ResetOutsideTraffic();
                break;
            case "people":
                var target = Math.Clamp(Convert.ToInt32(value), 0, neighbors.Count);
                if (population != target) previousPopulation ??= population;
                population = target;
                if (population <= DogOwner) ResetPepper();
                dayChanged = true;
                break;
            case "weather" or "clearWeather":
                var sky = Convert.ToString(value);
                weather = key == "weather" && sky is ("cloudy" or "rain" or "windy") ? sky : "clear";
                intelligence?.SetWeather(weather);
                dayChanged = true;
                break;
            case "randomness" or "sociability" or "eventFrequency":
                var setting = Convert.ToDouble(value);
                if (key == "randomness") cognitiveRandomness = setting;
                if (key == "sociability") cognitiveSociability = setting;
                if (key == "eventFrequency") cognitiveEvents = setting;
                intelligence?.Configure(key, setting); break;
            case "debug": debugMode = Convert.ToString(value) ?? "none"; break;
        }
        if (autonomous && (key is "traffic" or "people")) RetireInactivePairs();
    }

    private void SeekClock(double newHour, bool preserveTrips = false)
    {
        if (autonomous && !preserveTrips && newHour % 24 != ClockHour) { incidents.Reset(); ResetOutsideTraffic(); }
        hour = newHour;
        ResetPepper();
        openingMorning = false;
        manualTimeChange = dayChanged = true;
    }

    private void AdvanceClock(double seconds)
    {
        if (!dayCycle) return;
        // Snap only floating-point noise at minute boundaries. This keeps a
        // 20-tick minute from delaying openings or midnight by one frame.
        var minutes = hour * 60 + seconds * TownHoursPerSecond * 60;
        var nearest = Math.Round(minutes);
        if (Math.Abs(minutes - nearest) < 1e-9) minutes = nearest;
        hour = minutes / 60 % 24;
    }

    public Snapshot Advance(double realSeconds)
    {
        if (autonomous) return AdvanceSociety(realSeconds);
        var dt = paused ? 0 : Math.Clamp(realSeconds, 0, .35) * speed;
        var count = hour < 5.5 || hour > 21 ? (int)Math.Ceiling(population * .45) : population;
        PrepareActiveAgents(count);
        var steps = (int)Math.Ceiling(dt / .1);
        for (var step = 0; step < steps; step++)
        {
            var slice = dt / steps;
            elapsed += slice;
            AdvanceClock(slice);
            count = hour < 5.5 || hour > 21 ? (int)Math.Ceiling(population * .45) : population;
            PrepareActiveAgents(count);
            foreach (var neighbor in neighbors.Take(count)) MoveNeighbor(neighbor, slice);
            foreach (var car in cars.Take(traffic).Where(c => !c.Pending)) MoveCar(car, slice, count);
        }
        var activePeople = hour < 5.5 || hour > 21 ? (int)Math.Ceiling(population * .45) : population;
        return new(hour, elapsed, weather, paused, speed,
            cars.Select(c => new CarPose(c.Id, c.Kind, c.Position.X, c.Position.Z, c.Yaw, c.Velocity, c.Status, c.Id < traffic && !c.Pending, c.Turn)).ToArray(),
            neighbors.Select(n => new ResidentPose(n.Id, n.Name, n.Role, n.Female, n.Position.X, n.Position.Z, n.Yaw, n.State, n.Phase, n.Id < activePeople, n.Walking, n.VisitStage == "inside", n.ActionProgress)).ToArray());
    }

    // Leave the short pedestrian window available to anyone actually waiting.
    // A stale crossing target or a walker facing a red light cannot use it.
    private bool CrossingInUse(Car car, Stop stop, int activePeople, bool pedestrianTurn)
    {
        var node = stop.Node;
        if (!autonomous && pedestrianTurn) return true;
        var nearby = autonomous ? NearbyResidents(streets[node].Position, 12) : neighbors.Take(activePeople);
        foreach (var n in nearby)
        {
            if (n.Node / 4 != node) continue;
            if (!n.Crossing && (!pedestrianTurn || n.State != "Waiting to cross" || n.Path.Count == 0 || n.WaitingCrossing != n.Path[0])) continue;
            if (!autonomous) return true;
            if (!n.Crossing && TownLayout.HasSignal(node))
            {
                var horizontal = Math.Abs(walks[n.WaitingCrossing].Position.X - walks[n.Node].Position.X) > .5;
                if (TownLayout.SignalPhaseAt(node, elapsed) != (horizontal ? "east-west" : "north-south")) continue;
            }
            if (!incidents.DelayedBrake(car, n) && PedestrianConflict(car, stop, n)) return true;
        }
        return false;
    }

    internal void MoveCar(Car car, double dt, int activePeople)
    {
        if (!autonomous && car.Distance >= car.Route.Length) { car.Distance -= car.Route.Length; car.Passed.Clear(); }
        if (incidents.Collision?.Driver == car)
        {
            car.Velocity = 0;
            car.Status = "Stopped after a pedestrian accident";
            return;
        }
        var node = UpcomingStop(car);
        var desired = car.Cruise;
        if (car.Id >= FirstVisitor && car.ParkingStart < car.Route.Length)
            desired = Math.Min(desired, Math.Max(.2, Math.Sqrt(5 * (car.Route.Length - car.Distance))));
        var stopLimit = double.PositiveInfinity;
        car.Status = "Cruising through Maplewood"; car.Turn = car.Route.At(car.Distance + 4).Yaw - car.Yaw;
        if (node is not null && !car.Passed.Contains(node.Node))
        {
            var gap = node.Distance - car.Distance;
            if (gap < 13)
            {
                var atLine = gap < StopGap + .3;
                var posted = autonomous && TownLayout.HasStopSign(node.Node, node.EastWest);
                if (atLine && (!posted || car.Velocity < .05)) car.StopTime += dt;
                var stopped = autonomous ? !posted || car.StopTime >= PostedStopSeconds
                    : car.StopTime > .8 + car.Id % 4 * .17;
                var hasSlot = reservations.TryGetValue(node.Node, out var slot);
                var occupied = JunctionBlocked(car, node);
                var pedestrianTurn = hasSlot && slot.VehiclesUntil <= elapsed && !occupied && slot.PedestriansUntil > elapsed;
                var green = SignalAllows(node);
                if (autonomous && gap < StopGap + 3) incidents.CheckApproach(car, node);
                var crossing = (atLine || stopped) && CrossingInUse(car, node, activePeople, pedestrianTurn);
                // Look ahead while braking is still comfortable, but claim the
                // junction only at the line, inside its occupied radius.
                var clear = stopped && green && !occupied && !crossing &&
                    (autonomous && car.ManeuverUntil > car.Distance || !OlderLaneWaiter(car, node)) &&
                    HasExitRoom(car, node) && (!autonomous || !ManeuverBlocksJunction(car, node));
                if (!clear)
                {
                    var remaining = Math.Max(0, gap - StopGap);
                    desired = Math.Min(desired, autonomous ? (atLine ? 0 : Math.Sqrt(7 * remaining)) : remaining * 1.5);
                    // The light or a crossing can change on the last approach tick.
                    if (autonomous) stopLimit = remaining / dt;
                    if (atLine) car.Status = !green ? "Waiting for a green light" :
                        crossing ? "Yielding to a neighbor" : "Waiting at the intersection";
                }
                else if (atLine)
                {
                    var clearance = IntersectionClearance(car);
                    var vehiclesUntil = hasSlot && slot.VehiclesUntil > elapsed ? slot.VehiclesUntil : elapsed + (car.StopTime > 8 ? 28 : clearance);
                    reservations[node.Node] = (car.Id, elapsed + clearance, vehiclesUntil, Math.Max(elapsed + clearance, vehiclesUntil) + PedestrianAdmission);
                    if (autonomous && (car.TargetBay >= 0 || SpecialArrival(car, node)) && ReferenceEquals(car.Route.Stops[^1], node))
                    { car.ManeuverStart = car.Distance; car.ManeuverUntil = car.Route.Length; }
                    if (autonomous && car.Velocity < car.Cruise * .95)
                        car.Route.AccelerateUntil = car.Distance + 6;
                    car.Passed.Add(node.Node); car.StopTime = 0;
                }
            }
        }
        // The car's heading stays fixed through the following, merging and
        // braking checks. Compute it once here, before evaluating a future pose.
        var forward = new Point(Math.Sin(car.Yaw), Math.Cos(car.Yaw));
        foreach (var other in NearbyCars(car.Position, 6))
        {
            if (other == car) continue;
            if (autonomous && car.ManeuverUntil > car.Distance) continue;
            var offset = other.Position - car.Position;
            var ahead = offset.X * forward.X + offset.Z * forward.Z;
            var lateral = Math.Abs(offset.X * forward.Z - offset.Z * forward.X);
            if (ahead > 0 && ahead < 6 && lateral < 1.5 && Math.Cos(other.Yaw - car.Yaw) > .5) { desired = Math.Min(desired, Math.Max(0, (ahead - 4.5) * 1.8)); car.Status = "Following traffic"; }
        }
        if (autonomous && car.ManeuverUntil <= car.Distance && car.CurrentBay < 0 && !car.Passed.Any(id => car.Position.Distance(streets[id].Position) < 9))
            foreach (var merging in NearbyCars(car.Position, 16).Where(c => c != car && c.Trip && c.CurrentBay >= 0 && c.ManeuverUntil > c.Distance))
            {
                var bay = parkingBays[merging.CurrentBay];
                if (Math.Abs(forward.X * bay.Direction.X + forward.Z * bay.Direction.Z) < .95) continue;
                var join = bay.Exit - car.Position;
                var source = bay.Position - car.Position;
                var ahead = source.X * forward.X + source.Z * forward.Z;
                var lateral = Math.Abs(join.X * forward.Z - join.Z * forward.X);
                if (ahead > 6.5 && ahead < 16 && lateral < 4.5)
                { desired = 0; car.Status = "Giving a merging driver room"; car.BlockedBy = merging.Id; }
            }
        if (autonomous && car.ManeuverUntil <= car.Distance && car.CurrentBay >= 0 && car.Position.Distance(parkingBays[car.CurrentBay].Position) < 4)
            foreach (var passing in NearbyCars(car.Position, 14).Where(c => c != car && !c.Parking && c.CurrentBay < 0 && c.Status != "Giving a merging driver room"))
            {
                var source = parkingBays[car.CurrentBay].Position - passing.Position;
                var direction = parkingBays[car.CurrentBay].Direction;
                var passingDirection = passing.TargetBay >= 0 && passing.Route.Length - passing.Distance < 12
                    ? parkingBays[passing.TargetBay].Direction : new Point(Math.Sin(passing.Yaw), Math.Cos(passing.Yaw));
                if (Math.Abs(passingDirection.X * direction.X + passingDirection.Z * direction.Z) < .95) continue;
                var ahead = source.X * passingDirection.X + source.Z * passingDirection.Z;
                var side = Math.Abs(source.X * passingDirection.Z - source.Z * passingDirection.X);
                var committed = passing.Route.Length - passing.Distance < 12 ||
                    passing.Passed.Any(id => passing.Position.Distance(streets[id].Position) < 9);
                if (ahead > -5 && ahead < (committed ? 16 : 6.5) && side < 9)
                { desired = 0; car.Status = "Waiting for passing lane traffic"; }
            }
        foreach (var person in (autonomous ? NearbyResidents(car.Position, 7) : neighbors.Take(activePeople)).Where(p => p.Crossing))
        {
            if (autonomous && car.TargetBay >= 0 && car.Distance >= car.ParkingStart) continue;
            var offset = person.Position - car.Position;
            var ahead = offset.X * forward.X + offset.Z * forward.Z;
            var lateral = Math.Abs(offset.X * forward.Z - offset.Z * forward.X);
            if (!incidents.DelayedBrake(car, person) && ahead > 0 && ahead < 5 && lateral < 1.3) { desired = 0; car.Status = "Yielding to a neighbor"; }
        }
        if (!autonomous && (car.Parking || (car.Kind == "sedan" && car.Id % 4 == 0 && elapsed > car.NextPark && node is null && streets.All(n => n.Position.Distance(car.Position) > 9))))
        {
            if (!car.Parking) { car.Parking = true; car.ParkRemaining = 15; }
            desired = 0; car.ParkOffset = Approach(car.ParkOffset, .8, dt * .22);
            car.Status = car.Velocity > .1 ? "Pulling into a curbside space" : "Parked · a quick errand";
            if (car.Velocity < .1) car.ParkRemaining -= dt;
            if (car.ParkRemaining <= 0) { car.Parking = false; car.NextPark = elapsed + 110 + random.NextDouble() * 60; }
        }
        if (!car.Parking) car.ParkOffset = Approach(car.ParkOffset, 0, dt * .35);
        car.Velocity = autonomous ? Math.Min(stopLimit, DriverVelocity(car, forward, desired, dt)) : Approach(car.Velocity, desired, dt * (desired < car.Velocity ? 5.5 : 1.9));
        if (autonomous && car.Velocity > 0)
        {
            // The proposed position may already be turning. Share its own hull
            // across clearance checks and read other cars' current poses because
            // earlier drivers may already have moved during this tick.
            var predicted = car.Route.At(Math.Min(car.Route.Length, car.Distance + car.Velocity * dt));
            var hull = VehicleHull(predicted.Position, predicted.Yaw, car.Kind);
            car.BlockedBy = -1;
            foreach (var other in NearbyCars(predicted.Position, 8))
            {
                if (other == car || !VehicleFootprintsOverlap(hull, VehicleHull(other.Position, other.Yaw, other.Kind))) continue;
                car.BlockedBy = other.Id; car.Velocity = 0; car.Status = "Waiting for safe lane clearance";
                break;
            }
            // Through traffic must also respect the engines' reserved exits.
            var engines = incidents.Fire.Engines;
            var count = traffic + (incidents.Fire.Current == null ? 0 : engines.Count);
            for (var i = 0; i < count; i++)
            {
                var other = i < traffic ? cars[i] : engines[i - traffic];
                if (other == car || other.Pending || !other.Trip || other.ManeuverUntil <= other.Distance ||
                    !CorridorHits(other, other.Distance, other.ManeuverUntil, predicted.Position, predicted.Yaw, car.Kind)) continue;
                car.BlockedBy = other.Id; car.Velocity = 0; car.Status = "Giving a parking maneuver room";
                break;
            }
            var yielding = breakdowns.ReservedForInspection(car, hull);
            if (!yielding)
                foreach (var n in NearbyResidents(predicted.Position, 6))
                    if (PointInsideVehicle(n.Position, hull))
                    {
                        if (incidents.DelayedBrake(car, n) && car.Velocity > .4) { incidents.StartImpact(car, n); return; }
                        yielding = true; break;
                    }
            if (yielding) { car.Velocity = 0; car.Status = "Yielding to a neighbor"; }
            if (car.Velocity > 0 && !TrailerClear(car, car.Distance + car.Velocity * dt, predicted.Position, predicted.Yaw))
            { car.Velocity = 0; car.Status = "Waiting for the tow to clear"; }
        }
        var priorDistance = car.Distance;
        car.Distance += car.Velocity * dt;
        if (car.Distance >= car.Route.Length)
        {
            if (autonomous) { car.Distance = car.Route.Length; car.Velocity = 0; car.Trip = false; }
            else { car.Distance -= car.Route.Length; car.Passed.Clear(); }
        }
        if (!autonomous || car.Distance > priorDistance)
        {
            var pose = car.Route.At(car.Distance); car.Position = pose.Position + new Point(-Math.Cos(pose.Yaw), Math.Sin(pose.Yaw)) * car.ParkOffset; car.Yaw = pose.Yaw;
            car.Reversing = pose.Reversing;
            if (autonomous && car.Reversing && car.Velocity > .05) car.Status = "Backing into or out of curbside parking";
        }
    }

    private void PlanCar(Car car)
    {
        var left = random.Next(3); var right = random.Next(left + 1, 4);
        var top = random.Next(3); var bottom = random.Next(top + 1, 4);
        var corners = new List<int> { top * 4 + left, top * 4 + right, bottom * 4 + right, bottom * 4 + left };
        if (car.Id % 2 == 0) corners.Reverse();
        var ids = new List<int>();
        for (var i = 0; i < 4; i++) ids.AddRange(FindPath(streets, corners[i], corners[(i + 1) % 4]).SkipLast(1));
        var points = ids.Select(id => streets[id].Position).ToList();
        var route = new Route();
        for (var i = 0; i < points.Count; i++)
        {
            var start = points[i]; var end = points[(i + 1) % points.Count]; var direction = (end - start).Normalized;
            var side = new Point(-direction.Z, direction.X) * 1.65;
            var from = start + side + direction * 4.4;
            var to = end + side - direction * 4.4;
            route.AddLine(from, to);
            route.Stops.Add(new(ids[(i + 1) % ids.Count], route.Length + 4));
            var next = (points[(i + 2) % points.Count] - end).Normalized;
            var nextFrom = end + new Point(-next.Z, next.X) * 1.65 + next * 4.4;
            var p1 = to + direction * 4;
            var p2 = nextFrom - next * 4;
            for (var k = 1; k <= 20; k++)
            {
                var t = k / 20.0; var u = 1 - t;
                route.Add(to * (u * u * u) + p1 * (3 * u * u * t) + p2 * (3 * u * t * t) + nextFrom * (t * t * t));
            }
        }
        car.Route = route; car.Passed.Clear();
    }

    private void MoveNeighbor(Resident n, double dt)
    {
        if (autonomous) { MoveResident(n, dt); return; }
        n.Phase += dt; n.Walking = false;
        switch (n.Role)
        {
            case "newsboy": n.State = "Selling the Daily News · five cents"; n.Yaw = -.4; return;
            case "sweeper": n.State = n.Phase % 16 < 11 ? "sweeping" : "A well-earned breather"; n.Yaw = -Math.PI / 2; return;
            case "mechanic": n.State = n.Phase % 18 < 13 ? "repairing" : "Checking the engine"; n.Yaw = -Math.PI / 2; return;
            case "officer": n.State = "Directing Saturday traffic"; n.Yaw = n.Phase * .14; return;
            case "gardener": n.State = n.Phase % 12 < 9 ? "watering" : "Admiring the summer flowers"; n.Yaw = .4; return;
            case "seated": n.State = "Coffee and conversation"; n.Yaw = n.Id == 5 ? .3 : Math.PI; return;
            case "hopscotch":
                n.State = "hopscotch"; n.Position = Workplaces[7] + new Point(0, Math.Sin(n.Phase * .6) * 1.7); n.Yaw = Math.Sin(n.Phase * .6) > 0 ? 0 : Math.PI; return;
            case "chase":
                var a = n.Phase * .8 + n.Id * 1.7;
                n.Position = new(8.5 + Math.Sin(a) * 3, 7 + Math.Cos(a) * 2); n.Yaw = Math.Atan2(Math.Cos(a) * 3, -Math.Sin(a) * 2); n.State = "chasing"; n.Walking = true; return;
        }
        if (n.VisitStage.Length > 0)
        {
            n.Wait -= dt;
            var door = walks[n.Node];
            n.ActionProgress = Math.Clamp(1 - n.Wait / n.ActionDuration, 0, 1);
            n.Walking = n.VisitStage != "inside";
            if (n.VisitStage == "entering")
            {
                n.State = "Entering the shop"; n.Yaw = Math.Atan2(-door.Outward.X, -door.Outward.Z);
                n.Position = door.Position - door.Outward * (n.ActionProgress * 1.15);
                if (n.Wait <= 0) { n.VisitStage = "inside"; n.State = "Inside the shop"; n.Wait = 5 + random.NextDouble() * 8; n.ActionDuration = n.Wait; }
            }
            else if (n.VisitStage == "inside")
            {
                n.State = "Inside the shop";
                if (n.Wait <= 0) { n.VisitStage = "exiting"; n.State = "Leaving the shop"; n.Wait = n.ActionDuration = 1.2; }
            }
            else
            {
                n.State = "Leaving the shop"; n.Yaw = Math.Atan2(door.Outward.X, door.Outward.Z);
                n.Position = door.Position - door.Outward * ((1 - n.ActionProgress) * 1.15);
                if (n.Wait <= 0) { n.VisitStage = ""; n.Wait = 0; n.Position = door.Position; n.ActionProgress = 0; }
            }
            return;
        }
        if (n.Wait > 0)
        {
            n.Wait -= dt;
            if (n.Role == "postal" && walks[n.Node].Mailbox)
            {
                n.State = "Delivering a letter"; n.Yaw = Math.PI;
                n.ActionProgress = Math.Clamp(1 - n.Wait / n.ActionDuration, 0, 1);
            }
            else { n.State = n.Role == "postal" ? "Sorting the next letter" : "Taking in the afternoon"; n.ActionProgress = 0; }
            return;
        }
        n.ActionProgress = 0;
        if (n.Path.Count == 0)
        {
            var destination = n.Role == "postal" ? mailboxNodes[n.DeliveryIndex++ % mailboxNodes.Count] : random.Next(walks.Count);
            while (destination == n.Node) destination = n.Role == "postal" ? mailboxNodes[n.DeliveryIndex++ % mailboxNodes.Count] : random.Next(walks.Count);
            n.Path = new ArraySegment<int>(FindPath(walks, n.Node, destination)).Slice(1);
        }
        if (n.Path.Count == 0) return;
        FollowWalkingPath(n, dt, false);
    }

    private void FollowWalkingPath(Resident n, double dt, bool purposeful)
    {
        if (n.Path.Count == 0) return;
        var step = n.WalkingPace * dt * (weather == "rain" ? 1.15 : 1);
        if (n.ReturningToCurb && n.Crossing)
        {
            var curb = walks[n.Node].Position; var back = curb - n.Position;
            var hurry = autonomous && TownLayout.HasSignal(n.Node / 4) &&
                TownLayout.SignalPhaseAt(n.Node / 4, elapsed) != (Math.Abs(back.X) > Math.Abs(back.Z) ? "east-west" : "north-south");
            var next = n.Position + back.Normalized * Math.Min(back.Length, hurry ? 1.35 * step : n.Pace * dt);
            n.Walking = !NearbyCars(next, 6).Any(c => InsideVehicle(next, c));
            n.State = hurry && n.Walking ? "Running across" : "Returning to the curb";
            if (n.Walking) { n.Position = next; n.Yaw = Math.Atan2(back.X, back.Z); }
            if (n.Position.Distance(curb) < .01) { n.Crossing = false; n.ReturningToCurb = false; }
            return;
        }
        n.ReturningToCurb = false;
        var targetId = n.Path[0]; var target = walks[targetId].Position;
        if (n.Activity == "recess" && targetId < StreetCornerCount) target = Recess.RecessCorner(n, target);
        var crossing = IsCrosswalk(n.Node, targetId);
        // A change of destination can replace a curb detour with a crossing.
        // Discard the old waypoints before testing admission to the road.
        if (crossing)
        {
            n.Detour.Clear();
            n.DetourGoal = null;
        }
        else if (purposeful && n.Detour.Count > 0 && WalkDetour(n, target, dt)) return;
        if (purposeful && !crossing && fight.AvoidFight(n, target, dt, policeRun, waitingFight)) return;
        if (purposeful && !crossing && SkirtSleeper(n, target, dt)) return;
        var delta = target - n.Position;
        var walkPhase = !crossing || !autonomous || !TownLayout.HasSignal(n.Node / 4) ||
            TownLayout.SignalPhaseAt(n.Node / 4, elapsed) == (Math.Abs(delta.X) > Math.Abs(delta.Z) ? "east-west" : "north-south");
        var running = n.Crossing && !walkPhase;
        if (running) step *= 1.35;
        else if (n.Activity == "recess" && delta.Length > .08)
        {
            step = Recess.ClassStep(n, delta.Normalized, step);
            if (step < .001) { n.State = "Waiting for a classmate"; return; }
        }
        if (crossing && !n.Crossing)
        {
            if (n.Activity == "recess" && Recess.CrossingBlocked)
            { n.State = "Waiting for a classmate"; return; }
            if (n.WaitingCrossing != targetId || n.State != "Waiting to cross")
            {
                n.WaitingCrossing = targetId;
                n.CrossWaitBegan = elapsed;
            }
            var junction = n.Node / 4;
            var origin = streets[junction].Position;
            var signal = autonomous && TownLayout.HasSignal(junction);
            // Apply the same geometry in both directions. A car using the far
            // lane must not take a waiting pedestrian's turn on a parallel walk.
            bool Conflicts(Car c) => !autonomous || c.Id == Wrecker && dispatch is { Stage: RecoveryStage.Towing } ||
                LocalTurn(c, junction) is not { } turn || PedestrianSweep(c, turn, n.Position, target);
            var hasSlot = reservations.TryGetValue(junction, out var slot);
            var occupiedSlot = autonomous
                ? NearbyCars(origin, 18).Any(c => OccupiesIntersection(c.Id, junction) && Conflicts(c))
                : hasSlot && OccupiesIntersection(slot.Car, junction);
            var pedestrianTurn = hasSlot && slot.VehiclesUntil <= elapsed && !occupiedSlot && slot.PedestriansUntil > elapsed;
            var carTurn = occupiedSlot || hasSlot && !autonomous && slot.VehiclesUntil > elapsed;
            var closeCar = NearbyCars(origin, 12).Any(c => c.Position.Distance(origin) < 12 && c.Velocity > .8 &&
                (!pedestrianTurn || c.Passed.Contains(junction)) && Conflicts(c));
            // Give a stopped driver the next gap between groups. People who
            // already stepped off the curb keep priority until their lane clears.
            var waitLimit = !autonomous || signal ? 8 : hasSlot && slot.VehiclesUntil > elapsed ? 0 : 2.5;
            var longWaiter = NearbyCars(origin, 16).Any(c => !c.Parking && !c.Broken && c.StopTime > waitLimit &&
                c.Position.Distance(origin) < (c.CurrentBay >= 0 ? 16 : 10) &&
                UpcomingStop(c) is { } stop && stop.Node == junction && SignalAllows(stop) &&
                Conflicts(c) && HasExitRoom(c, stop));
            var direction = delta.Normalized;
            if (!walkPhase) { n.State = "Waiting to cross"; return; }
            var occupied = NearbyCars(n.Position, 14).Any(c => {
                if (purposeful)
                {
                    var hull = VehicleHull(c.Position, c.Yaw, c.Kind); var hullOffset = hull.Center - n.Position;
                    var hullAlong = hullOffset.X * direction.X + hullOffset.Z * direction.Z;
                    var hullAcross = Math.Abs(hullOffset.X * direction.Z - hullOffset.Z * direction.X);
                    var hullFacing = Math.Abs(hull.Forward.X * direction.X + hull.Forward.Z * direction.Z);
                    var hullSide = Math.Abs(hull.Side.X * direction.X + hull.Side.Z * direction.Z);
                    return hullAlong > -(hull.Length * hullFacing + hull.Width * hullSide + .2) &&
                        hullAlong < delta.Length + hull.Length * hullFacing + hull.Width * hullSide + .2 &&
                        hullAcross < hull.Length * hullSide + hull.Width * hullFacing + .2;
                }
                var offset = c.Position - n.Position;
                var along = offset.X * direction.X + offset.Z * direction.Z;
                var across = Math.Abs(offset.X * direction.Z - offset.Z * direction.X);
                var facing = Math.Abs(Math.Sin(c.Yaw) * direction.X + Math.Cos(c.Yaw) * direction.Z);
                var side = Math.Abs(Math.Sin(c.Yaw) * direction.Z - Math.Cos(c.Yaw) * direction.X);
                return along > -(2.3 * facing + 1.05 * side) && along < delta.Length + 2.3 * facing + 1.05 * side && across < 2.3 * side + 1.05 * facing + .2;
            });
            if (closeCar || occupied || carTurn || (longWaiter && !pedestrianTurn)) { n.State = "Waiting to cross"; return; }
            if (n.Activity == "recess") Recess.RecordCrossing();
        }
        // Admission ends the wait. A historic crossing must not disqualify a
        // pedestrian from later pavement activities after visiting a venue.
        n.WaitingCrossing = -1;
        n.Crossing = crossing;
        n.State = running ? "Running across" : crossing ? "crossing" : walks[targetId].Entrance && n.Path.Count == 1 && delta.Length < 1.4 ? DoorAction(n, targetId, true) : n.Role == "postal" ? "On the afternoon mail route" : n.Role == "dogowner" ? "Walking with Pepper" : "walking";
        n.Walking = true; n.Yaw = Math.Atan2(delta.X, delta.Z);
        // Compute the proposed step once for all nearby cars. If it is blocked
        // mid-crossing, check the whole route back to the curb before retreating.
        if (purposeful && VehicleBlocksStep(n.Position, n.Position + delta.Normalized * Math.Min(delta.Length, step)))
        {
            if (crossing && n.Position.Distance(walks[n.Node].Position) > .12)
            {
                var back = walks[n.Node].Position - n.Position;
                var samples = Math.Max(1, (int)Math.Ceiling(back.Length / .15));
                var clear = true;
                for (var i = 1; i <= samples; i++)
                {
                    var point = n.Position + back * (i / (double)samples);
                    if (VehicleBlocksStep(point, point)) { clear = false; break; }
                }
                n.ReturningToCurb = clear;
            }
            if (!crossing && WalkDetour(n, target, dt)) return;
            n.Walking = false; n.State = "Waiting for a vehicle to clear"; return;
        }
        if (delta.Length <= step + .08)
        {
            n.Position = target; n.Node = targetId; n.Path = n.Path.Slice(1); n.Crossing = false;
            if (n.Path.Count == 0)
            {
                if (purposeful) { n.Walking = false; return; }
                if (walks[targetId].Entrance) { n.VisitStage = "entering"; n.Wait = n.ActionDuration = 1.2; n.State = "Entering the shop"; }
                else if (walks[targetId].Mailbox && n.Role == "postal") { n.Wait = n.ActionDuration = 3.5; n.State = "Delivering a letter"; n.Yaw = Math.PI; }
                else { n.Wait = 1 + random.NextDouble() * 6; n.State = "Taking in the afternoon"; }
            }
        }
        else n.Position += delta.Normalized * step;
    }

    private int[] FindPath(List<Node> graph, int start, int goal)
    {
        var key = (ReferenceEquals(graph, streets), start, goal);
        if (autonomous && pathCache.TryGetValue(key, out var cached)) return cached;
        var frontier = new PriorityQueue<int, double>(); frontier.Enqueue(start, 0);
        var from = new Dictionary<int, int>(); var cost = new Dictionary<int, double> { [start] = 0 };
        while (frontier.TryDequeue(out var current, out _))
        {
            if (current == goal) break;
            foreach (var next in graph[current].Edges)
            {
                var newCost = cost[current] + graph[current].Position.Distance(graph[next].Position);
                if (cost.TryGetValue(next, out var existing) && newCost >= existing) continue;
                cost[next] = newCost; from[next] = current;
                frontier.Enqueue(next, newCost + graph[next].Position.Distance(graph[goal].Position));
            }
        }
        if (!cost.ContainsKey(goal)) throw new InvalidOperationException("The town path graph is disconnected.");
        var path = new List<int> { goal };
        while (path[^1] != start) path.Add(from[path[^1]]);
        path.Reverse();
        var nodes = path.ToArray();
        if (autonomous) pathCache[key] = nodes;
        return nodes;
    }
    private static void Connect(List<Node> graph, int a, int b) { graph[a].Edges.Add(b); graph[b].Edges.Add(a); }
    private static double Approach(double value, double target, double amount) => value < target ? Math.Min(value + amount, target) : Math.Max(value - amount, target);
    private static double IntersectionClearance(Car car) => 2 * (StopGap + 1) / car.Cruise + car.Cruise / 3.8 + .5;
    private bool CanPlaceCar(Car car, Point position, int activeCars, int activePeople) =>
        streets.All(n => n.Position.Distance(position) > 9) &&
        (!autonomous || PropCarPositions.All(p => p.Distance(position) > 4.5)) &&
        cars.Take(activeCars).Where(c => c != car && !c.Pending).All(c => c.Position.Distance(position) > 6) &&
        neighbors.Take(activePeople).All(n => n.Position.Distance(position) > 3);
    private bool OccupiesIntersection(int carId, int node)
    {
        if (carId >= traffic && carId < FirstVisitor) return false;
        var car = RoadUser(carId);
        return !car.Pending && car.Passed.Contains(node) &&
            (car.Position.Distance(streets[node].Position) < 9 || TailInJunction(carId, node) ||
                autonomous && car.ManeuverUntil > car.Distance &&
                car.Route.Stops.Any(s => s.Node == node && s.Distance >= car.ManeuverStart && s.Distance <= car.ManeuverUntil));
    }
    private static Stop? UpcomingStop(Car car) =>
        car.Route.Stops.FirstOrDefault(s => s.Distance > car.Distance - 2 && s.Distance < car.Distance + 16);

    private bool OlderLaneWaiter(Car car, Stop stop)
    {
        // Give responding engines the next free turn, while retaining the
        // same pedestrian, exit and swept-path checks as all road traffic.
        bool Responding(Car vehicle) => vehicle.Kind == "fire" && incidents.Fire.Current is { ClearAt: < 0 };
        if (Responding(car)) return false;
        // A tow needs more space than a single motor. If short cars keep
        // filling its exit at every green downstream, the pair never fits.
        // Let that lane drain while the truck waits, leaving other exits free.
        if (!TownLayout.HasSignal(stop.Node) && car.Id != Wrecker && dispatch is { Stage: RecoveryStage.Towing } &&
            cars[Wrecker] is { Trip: true, StopTime: > 8 } tow &&
            tow.StopTime > car.StopTime + .1 && !tow.Passed.Contains(stop.Node) && UpcomingStop(tow) is { } turn &&
            turn.Node == stop.Node && !SpecialArrival(tow, turn) &&
            tow.Route.At(JunctionEnd(tow, turn)).Position.Distance(car.Route.At(JunctionEnd(car, stop)).Position) < 1.8 &&
            !CorridorHits(tow, tow.Distance, JunctionEnd(tow, turn), car.Position, car.Yaw, car.Kind))
            return true;
        // A car still parked beside this queue cannot leave until the queue
        // moves. Give older drivers already in the lane the next available gap.
        var origin = streets[stop.Node].Position;
        return NearbyCars(origin, 12).Any(other =>
            other != car && other.CurrentBay < 0 && (other.StopTime > car.StopTime + .1 || Responding(other)) &&
            (!autonomous || other.Trip && !other.Parking && !other.Broken && !other.AwaitingBay) &&
            other.Position.Distance(origin) < 10 && !other.Passed.Contains(stop.Node) &&
            // A legal circuit may visit this junction twice, with different exits.
            // Test the same upcoming turn as MoveCar, never a previous visit.
            UpcomingStop(other) is { } otherStop && otherStop.Node == stop.Node &&
            SignalAllows(otherStop) && HasExitRoom(other, otherStop) &&
            (!autonomous ||
                CorridorsOverlap(car, car.Distance, JunctionEnd(car, stop), other, other.Distance, JunctionEnd(other, otherStop)) &&
                !CrossingInUse(other, otherStop, population, false) && !ManeuverBlocksJunction(other, otherStop)));
    }
    internal bool HasExitRoom(Car car, Stop stop)
    {
        // A coupled pair needs a full extra vehicle length beyond the
        // crosswalk. Prevent a queued truck from stranding the tail in it.
        if (car.Id == Wrecker && dispatch is { Stage: RecoveryStage.Towing } &&
            !SpecialArrival(car, stop))
        {
            var end = Math.Min(car.Route.Length, (stop.ExitDistance ?? stop.Distance + 9) + TowGap);
            return !ActiveRoadUsers().Any(other => other != car && other != dispatch.Motor &&
                CorridorHits(car, car.Distance, end, other.Position, other.Yaw, other.Kind));
        }
        if (autonomous && (car.TargetBay >= 0 || SpecialArrival(car, stop)) && ReferenceEquals(car.Route.Stops[^1], stop))
            return ActiveRoadUsers().Where(c => c != car).All(other =>
                !CorridorHits(car, car.Distance, car.Route.Length, other.Position, other.Yaw, other.Kind));
        var exit = car.Route.At((stop.ExitDistance ?? stop.Distance + 9) % car.Route.Length);
        return NearbyCars(exit.Position, 7).Where(c => c != car).All(other => {
            var offset = other.Position - exit.Position;
            var ahead = offset.X * Math.Sin(exit.Yaw) + offset.Z * Math.Cos(exit.Yaw);
            var lateral = Math.Abs(offset.X * Math.Cos(exit.Yaw) - offset.Z * Math.Sin(exit.Yaw));
            return ahead <= -4.5 || ahead >= 4.5 || lateral >= 1.8 || Math.Cos(other.Yaw - exit.Yaw) <= .5;
        });
    }
    private static bool InsideCar(Point point, Car car)
    {
        var offset = point - car.Position;
        return Math.Abs(offset.X * Math.Sin(car.Yaw) + offset.Z * Math.Cos(car.Yaw)) < 2.5 &&
            Math.Abs(offset.X * Math.Cos(car.Yaw) - offset.Z * Math.Sin(car.Yaw)) < 1.25;
    }
    private void PrepareActiveAgents(int count)
    {
        if (autonomous) { PrepareSocietyPopulation(); return; }
        foreach (var car in cars.Take(traffic).Where(c => c.Id >= lastTraffic || c.Pending))
        {
            if (CanPlaceCar(car, car.Position, traffic, count)) { car.Pending = false; continue; }
            car.Pending = true; car.Status = "Waiting for a safe space";
            for (var attempt = 1; attempt <= Math.Ceiling(car.Route.Length * 2); attempt++)
            {
                var distance = (car.Distance + attempt * .5) % car.Route.Length;
                var pose = car.Route.At(distance);
                if (!CanPlaceCar(car, pose.Position, traffic, count)) continue;
                car.Distance = distance; car.Position = pose.Position; car.Yaw = pose.Yaw; car.Velocity = car.StopTime = car.ParkOffset = 0;
                car.Parking = car.Pending = false; car.NextPark = elapsed + 30; car.Status = "Rejoining Saturday traffic";
                car.Passed.Clear(); foreach (var stop in car.Route.Stops.Where(s => s.Distance < distance + StopGap)) car.Passed.Add(stop.Node);
                break;
            }
        }
        foreach (var n in neighbors.Skip(lastPopulation).Take(Math.Max(0, count - lastPopulation)).Where(n => n.Crossing))
        {
            if (!cars.Take(traffic).Where(c => !c.Pending).Any(c => InsideCar(n.Position, c))) continue;
            var corner = walks.Skip(n.Node / 4 * 4).Take(4).OrderBy(p => p.Position.Distance(n.Position)).First(p => !cars.Take(traffic).Where(c => !c.Pending).Any(c => InsideCar(p.Position, c)));
            var destination = n.Path.Count > 0 ? n.Path[^1] : corner.Id;
            n.Node = corner.Id; n.Position = corner.Position; n.Crossing = n.Walking = false; n.State = "Waiting to cross";
            n.Path = new ArraySegment<int>(FindPath(walks, n.Node, destination)).Slice(1);
        }
        lastTraffic = traffic; lastPopulation = count;
    }
    internal bool SignalAllows(Stop stop) => !autonomous || !TownLayout.HasSignal(stop.Node) ||
        TownLayout.SignalPhaseAt(stop.Node, elapsed) == (stop.EastWest ? "east-west" : "north-south");
}
