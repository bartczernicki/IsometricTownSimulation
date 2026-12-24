using IsometricTownSimulation.Activities;
using IsometricTownSimulation.Animals;
using IsometricTownSimulation.Diagnostics;
using IsometricTownSimulation.Employment;
using IsometricTownSimulation.Events;
using IsometricTownSimulation.Events.Scheduled;
using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Housing;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Layouts;
using IsometricTownSimulation.Residents;
using IsometricTownSimulation.Services.Fuel;
using IsometricTownSimulation.Services.Police;
using IsometricTownSimulation.Snapshots;
using IsometricTownSimulation.Transportation.Commuting;
using IsometricTownSimulation.Transportation.Parking;
using IsometricTownSimulation.Transportation.Recovery;
using IsometricTownSimulation.Transportation.Roads;
using IsometricTownSimulation.Transportation.Vehicles;
using IsometricTownSimulation.Venues;
using IsometricTownSimulation.Workers;

namespace IsometricTownSimulation;

/// <summary>
/// Advances the town clock, residents, vehicles, and events, and produces snapshots for the renderer.
/// Each town owns its feature instances, shared map, simulation clock, and random streams.
/// </summary>
public sealed partial class TownSimulation
{
    /// <summary>The Saturday bulletin in start-time order, including scenes that run past midnight.</summary>
    public static readonly DailyScene[] Saturday = SaturdayProgram.Scenes;

    internal const string BarClosing = "barclose";
    internal const int BarCloseHour = LastCall.CloseHour;
    internal const double FixedStep = .05;
    // Only the calendar advances at one minute per simulation second. Motion,
    // signals, trains and animations continue to use elapsed simulation time.
    internal const double TownHoursPerSecond = 1.0 / 60;

    internal const double StartHour = 6;
    internal const string StartWeather = "windy";
    internal const bool StartDayCycle = true;

    // Both browser hosts start the same way. A saved hour or a seed switch
    // can replace this opening before the first snapshot is requested.
    internal static TownSimulation CreateGame(int seed, bool worker = false)
    {
        var town = new TownSimulation(seed, true)
        {
            hour = StartHour, dayCycle = StartDayCycle, ThrottleWorkerDebug = worker
        };
        town.Homes.BeginClockChange(opening: true);
        return town;
    }

    private readonly bool autonomous;
    private readonly Dictionary<(bool Road, int Start, int Goal), int[]> pathCache = [];
    private string debugMode = "none";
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
    internal const double StopGap = 8;
    internal const double PostedStopSeconds = .25;
    internal const double PedestrianAdmission = 3;
    private static readonly double[] RoadX = [-47, -20, 20, 47];
    internal static IReadOnlyList<double> RoadColumns { get; } = Array.AsReadOnly(RoadX);
    private readonly double[] RoadZ;
    internal int StreetCornerCount => streets.Count * 4;
    private readonly bool[] crosswalks;
    private readonly CrossingArm[] sidewalkEnds = [];

    public TownLayout Layout => new(RoadX, RoadZ)
    {
        ParkingBays = Parking.Sites, ServiceBays = Parking.ServiceSites,
        BikeRacks = Bicycles.Racks, SidewalkEnds = sidewalkEnds
    };

    internal ActivityLocations ActivityLocations { get; }
    internal Bicycles Bicycles { get; }
    internal Commutes Commutes { get; }
    internal Courtesy Courtesy { get; }
    internal EventCoordinator Events { get; }
    internal FuelService Fuel { get; }
    internal Homes Homes { get; }
    internal Interiors Interiors { get; }
    internal Lens Lens { get; }
    internal Maneuvers Maneuvers { get; }
    internal Moments Moments { get; }
    internal Neighborhood Neighborhood { get; }
    internal NightWalks NightWalks { get; }
    internal ParkingManager Parking { get; }
    internal Pepper Pepper { get; }
    internal PoliceDispatch Police { get; }
    internal VehicleRecovery Recovery { get; }
    internal Traffic RoadTraffic { get; }
    internal SceneGeometry SceneGeometry { get; }
    internal DailySchedule Schedule { get; }
    internal ScheduledEvents Scheduled { get; }
    internal Society Society { get; }
    internal Stories Stories { get; }
    internal VenueVisits VenueVisits { get; }
    internal Visitors Visitors { get; }
    internal WalkDetours WalkDetours { get; }
    internal Workdays Workdays { get; }
    internal WorkerDebugCache WorkerDebug { get; }
    internal SaturdayProgram Program { get; }

    // Only the renderer stream can reuse overlays. Native inspection always samples the current state.
    internal bool ThrottleWorkerDebug { get; init; }

    internal bool Autonomous => autonomous;
    internal double Hour => hour;
    internal double Speed => speed;
    internal string Weather => weather;
    internal string DebugMode => debugMode;
    internal int LastPopulation => lastPopulation;
    internal IReadOnlyList<Resident> Residents => neighbors;
    internal IReadOnlyList<Car> Cars => cars;
    internal IReadOnlyList<Node> Streets => streets;
    internal IReadOnlyList<Node> Walks => walks;
    internal IReadOnlyList<int> MailboxNodes => mailboxNodes;
    internal IReadOnlyList<double> RoadRows => RoadZ;
    internal IReadOnlyDictionary<int, (int Car, double Until, double VehiclesUntil, double PedestriansUntil)> Reservations => reservations;
    internal bool DayCycle => dayCycle;
    internal bool Paused => paused;
    internal double Elapsed => elapsed;
    internal double EventFrequency => Society.EventFrequency;
    internal int Population => population;
    internal int Traffic => traffic;
    internal IntelligenceWorld? Intelligence => Society.Intelligence;
    internal IntelligenceWorld Brain => Intelligence ??
        throw new InvalidOperationException("Resident intelligence is disabled for this town.");
    internal IEnumerable<Resident> ActiveResidents => neighbors.Take(population);
    internal Resident Resident(int id) => neighbors[id];
    internal Car Vehicle(int id) => cars[id];

    // Wrap the town clock into [0, 24) even when the hour is negative.
    internal double ClockHour => (hour % 24 + 24) % 24;

    internal Point StreetPosition(int node) => streets[node].Position;
    internal Point WalkPosition(int node) => walks[node].Position;
    internal bool NearJunction(Point position) => streets.Any(s => s.Position.Distance(position) < 7);
    internal int[] FindWalkPath(int start, int goal) => FindPath(walks, start, goal);
    internal int EntranceNode(Point point) => walks.Single(w => w.Entrance && w.Position == point).Id;
    internal double RoadRow(int index) => RoadZ[index];
    internal Point Mailbox(int house) => walks[mailboxNodes[house]].Position;
    internal double MailboxYaw(int house) => walks[mailboxNodes[house]].MailYaw;

    internal (Point Position, Point Outward) NearestEntrance(Point entry)
    {
        var door = walks.Where(w => w.Entrance).MinBy(w => w.Position.Distance(entry))!;
        return (door.Position, door.Outward);
    }

    internal void AddWalkNode(Node node) => walks.Add(node);
    internal void ConnectWalks(int a, int b) => Connect(walks, a, b);

    internal void ReserveIntersection(int node, int car, double until) =>
        reservations[node] = (car, until, until, until + PedestrianAdmission);
    internal void ReleaseIntersection(int node) => reservations.Remove(node);

    internal void Pause() => paused = true;
    internal void RestoreElapsed(double savedElapsed) => elapsed = savedElapsed;
    internal void RememberActiveCounts()
    {
        lastPopulation = population;
        lastTraffic = traffic;
    }

    internal void AdvanceFixedClock()
    {
        elapsed += FixedStep;
        AdvanceClock(FixedStep);
    }

    internal bool IsCrosswalk(int from, int to)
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
        Events = new(this, seed);
        random = new(seed);
        Scheduled = new(this, seed);
        VenueVisits = new(this, seed);
        Program = new(this, Scheduled.Bijou, Scheduled.Meals);
        ActivityLocations = new(this);
        Schedule = new(this);
        NightWalks = new(this);
        Pepper = new(this);
        Lens = new(this);
        Workdays = new(this);
        Moments = new(this);
        SceneGeometry = new(this);
        Homes = new(this);
        Neighborhood = new(this);
        Courtesy = new(this);
        Society = new(this);
        Stories = new(this);
        Fuel = new(this);
        Police = new(this);
        Commutes = new(this);
        Parking = new(this);
        Recovery = new(this);
        Maneuvers = new(this);
        RoadTraffic = new(this);
        WalkDetours = new(this);
        Bicycles = new(this);
        Visitors = new(this);
        Interiors = new(this);
        WorkerDebug = new(this);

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
        foreach (var mailbox in Layout.MailStops)
        {
            var stop = new Node(walks.Count, new(mailbox.X, mailbox.Z))
                { Mailbox = true, Outward = new(mailbox.FacingX, mailbox.FacingZ) };
            if (autonomous && mailboxNodes.Count < TownLayout.CottageSites.Length) AddCottageStop(stop);
            else
            {
                var pavement = walks.Take(StreetCornerCount).MinBy(n => n.Position.Distance(stop.Position))!;
                walks.Add(stop);
                Connect(walks, pavement.Id, stop.Id);
            }
            mailboxNodes.Add(stop.Id);
        }
        for (var i = 0; i < (autonomous ? Visitors.ResidentFleetSize : 24); i++)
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
            foreach (var cottage in TownLayout.CottageSites)
            {
                var gate = new Node(walks.Count, cottage.Gate) { Outward = cottage.Outward };
                AddCottageStop(gate);
                walks.Add(new(walks.Count, cottage.Door, true) { Outward = cottage.Outward });
                Connect(walks, gate.Id, walks.Count - 1);
            }
            foreach (var point in TownLayout.CottageRefuges)
                AddCottageStop(new(walks.Count, point) { Outward = new(-1, 0) });
            Society.Initialize(seed);
        }
    }

    // Keep the continuous corner-to-corner pavement and link each gate and
    // letter stop along it. A diagonal from the corner would cut the garden.
    private void AddCottageStop(Node stop)
    {
        var vertical = stop.Outward.X != 0;
        double Along(Node n) => vertical ? n.Position.Z : n.Position.X;
        double Across(Node n) => vertical ? n.Position.X : n.Position.Z;
        var sidewalk = walks.Where(n => !n.Entrance && Math.Abs(Across(n) - Across(stop)) < .01);
        var before = sidewalk.Where(n => Along(n) < Along(stop)).MaxBy(Along);
        var after = sidewalk.Where(n => Along(n) > Along(stop)).MinBy(Along);
        if (before is null || after is null || !before.Edges.Contains(after.Id) || IsCrosswalk(before.Id, after.Id))
            throw new InvalidOperationException("A cottage stop must join its own sidewalk block.");
        walks.Add(stop);
        Connect(walks, before.Id, stop.Id);
        Connect(walks, after.Id, stop.Id);
    }

    /// <summary>
    /// Starts a fire at the selected apartment building, including a vacant one.
    /// Returns false for an unknown building, disabled intelligence, or a crew already on a call.
    /// </summary>
    public bool StartApartmentFire(string buildingId) => Events.StartApartmentFire(buildingId);

    public MomentVisit? PauseForMoment(string id) => Moments.PauseForMoment(id);
    public ActivityPose? GetActivity(int id) => ActivityLocations.GetActivity(id);
    public PlaceHours[] GetPlaceHours() => ActivityLocations.GetPlaceHours();
    public InspectorReport? Inspect(string id, bool detailed = true, bool graph = false) => Society.Inspect(id, detailed, graph);
    public string ExportMemory() => Society.ExportMemory();
    public SocietyIncident[] GetIncidents() => Society.GetIncidents();
    public void ImportMemory(string json) => Society.ImportMemory(json);
    public void SetFocus(double x, double z) => Society.SetFocus(x, z);

    /// <summary>
    /// Advances one fixed step at a time. The callback owns each observation array and can
    /// retain it. Returning null lets the simulation count nearby residents locally.
    /// </summary>
    public Task<Snapshot> AdvanceParallel(double realSeconds, Func<AgentObservation[], Task<int[]?>> calculateCrowding) =>
        Society.AdvanceParallel(realSeconds, calculateCrowding);

    public void Configure(string key, object value)
    {
        switch (key)
        {
            case BarClosing when autonomous:
                if (VenueVisits.LastCall.Planned && (VenueVisits.ClosingWindow(ClockHour) || VenueVisits.ClosingCrowdAtDoor))
                {
                    if (ClockHour == BarCloseHour) break;
                    hour = BarCloseHour;
                }
                else
                {
                    if (ClockHour != BarCloseHour) SeekClock(BarCloseHour, preserveTrips: true);
                    VenueVisits.ClosingSeek = true;
                }
                Schedule.RequestRefresh();
                break;
            case "time":
                VenueVisits.ClosingSeek = false;
                SeekClock(Convert.ToDouble(value));
                break;
            case "speed": speed = Math.Clamp(Convert.ToDouble(value), .5, 4); break;
            case "paused": paused = Convert.ToBoolean(value); break;
            case "dayCycle": dayCycle = Convert.ToBoolean(value); Schedule.RequestRefresh(); break;
            case "traffic":
                traffic = Math.Clamp(Convert.ToInt32(value), 0, cars.Count);
                if (autonomous && traffic == 0) Visitors.ResetOutsideTraffic();
                break;
            case "people":
                var target = Math.Clamp(Convert.ToInt32(value), 0, neighbors.Count);
                if (population != target) Schedule.RecordPopulationChange(population);
                population = target;
                if (population <= Pepper.DogOwner) Pepper.Reset();
                Schedule.RequestRefresh();
                break;
            case "weather" or "clearWeather":
                var sky = Convert.ToString(value);
                weather = key == "weather" && sky is ("cloudy" or "rain" or "windy") ? sky : "clear";
                Intelligence?.SetWeather(weather);
                Schedule.RequestRefresh();
                break;
            case "randomness" or "sociability" or "eventFrequency":
                Society.Configure(key, Convert.ToDouble(value));
                break;
            case "debug": debugMode = Convert.ToString(value) ?? "none"; break;
        }
        if (autonomous && (key is "traffic" or "people")) Society.RetireInactivePairs();
    }

    /// <summary>
    /// Reschedules household routines after a clock edit. In autonomous mode,
    /// changing the time of day also clears active incidents and outside traffic
    /// unless <paramref name="preserveTrips"/> is set.
    /// </summary>
    private void SeekClock(double newHour, bool preserveTrips = false)
    {
        if (autonomous && !preserveTrips && newHour % 24 != ClockHour) { Events.Incidents.Reset(); Visitors.ResetOutsideTraffic(); }
        hour = newHour;
        Pepper.Reset();
        Homes.BeginClockChange();
        Schedule.RequestRefresh();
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

    /// <summary>
    /// Advances the simulation and returns the current town snapshot.
    /// A paused town still produces a snapshot without advancing time.
    /// </summary>
    /// <param name="realSeconds">
    /// Elapsed real time, clamped to 0 through 0.35 seconds before applying the speed multiplier.
    /// </param>
    public Snapshot Advance(double realSeconds)
    {
        if (autonomous) return Society.Advance(realSeconds);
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

    /// <summary>
    /// Checks whether pedestrians have priority over the vehicle's path.
    /// In autonomous mode a waiting pedestrian must still be headed for this
    /// crossing and have permission to enter it during the pedestrian phase.
    /// </summary>
    internal bool CrossingInUse(Car car, Stop stop, int activePeople, bool pedestrianTurn)
    {
        var node = stop.Node;
        if (!autonomous && pedestrianTurn) return true;
        var nearby = autonomous ? Society.NearbyResidents(streets[node].Position, 12) : neighbors.Take(activePeople);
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
            if (!Events.Incidents.DelayedBrake(car, n) && Maneuvers.PedestrianConflict(car, stop, n)) return true;
        }
        return false;
    }

    /// <summary>
    /// Advances a vehicle along its route subject to signals, junction priority,
    /// and pedestrian crossings. In autonomous mode the proposed movement must
    /// also clear nearby vehicles and reserved maneuvers.
    /// </summary>
    internal void MoveCar(Car car, double dt, int activePeople)
    {
        if (!autonomous && car.Distance >= car.Route.Length) { car.Distance -= car.Route.Length; car.Passed.Clear(); }
        if (Events.Incidents.Collision?.Driver == car)
        {
            car.Velocity = 0;
            car.Status = "Stopped after a pedestrian accident";
            return;
        }
        var node = UpcomingStop(car);
        var desired = car.Cruise;
        if (car.Id >= Visitors.FirstVisitor && car.ParkingStart < car.Route.Length)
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
                var occupied = Maneuvers.JunctionBlocked(car, node);
                var pedestrianTurn = hasSlot && slot.VehiclesUntil <= elapsed && !occupied && slot.PedestriansUntil > elapsed;
                var green = SignalAllows(node);
                if (autonomous && gap < StopGap + 3) Events.Incidents.CheckApproach(car, node);
                var crossing = (atLine || stopped) && CrossingInUse(car, node, activePeople, pedestrianTurn);
                // Look ahead while braking is still comfortable, but claim the
                // junction only at the line, inside its occupied radius.
                var clear = stopped && green && !occupied && !crossing &&
                    (autonomous && car.ManeuverUntil > car.Distance || !OlderLaneWaiter(car, node)) &&
                    HasExitRoom(car, node) && (!autonomous || !Maneuvers.ManeuverBlocksJunction(car, node));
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
                    if (autonomous && (car.TargetBay >= 0 || Recovery.SpecialArrival(car, node)) && ReferenceEquals(car.Route.Stops[^1], node))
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
        foreach (var other in Society.NearbyCars(car.Position, 6))
        {
            if (other == car) continue;
            if (autonomous && car.ManeuverUntil > car.Distance) continue;
            var offset = other.Position - car.Position;
            var ahead = offset.X * forward.X + offset.Z * forward.Z;
            var lateral = Math.Abs(offset.X * forward.Z - offset.Z * forward.X);
            if (ahead > 0 && ahead < 6 && lateral < 1.5 && Math.Cos(other.Yaw - car.Yaw) > .5)
            {
                desired = Math.Min(desired, Math.Max(0, (ahead - Society.FollowingDistance(car, other)) * 1.8));
                car.Status = "Following traffic";
            }
        }
        if (autonomous && car.ManeuverUntil <= car.Distance && car.CurrentBay < 0 && !car.Passed.Any(id => car.Position.Distance(streets[id].Position) < 9))
            foreach (var merging in Society.NearbyCars(car.Position, 16).Where(c => c != car && c.Trip && c.CurrentBay >= 0 && c.ManeuverUntil > c.Distance))
            {
                var bay = Parking.Bays[merging.CurrentBay];
                if (Math.Abs(forward.X * bay.Direction.X + forward.Z * bay.Direction.Z) < .95) continue;
                var join = bay.Exit - car.Position;
                var source = bay.Position - car.Position;
                var ahead = source.X * forward.X + source.Z * forward.Z;
                var lateral = Math.Abs(join.X * forward.Z - join.Z * forward.X);
                if (ahead > 6.5 && ahead < 16 && lateral < 4.5)
                { desired = 0; car.Status = "Giving a merging driver room"; car.BlockedBy = merging.Id; }
            }
        if (autonomous && car.ManeuverUntil <= car.Distance && car.CurrentBay >= 0 && car.Position.Distance(Parking.Bays[car.CurrentBay].Position) < 4)
            foreach (var passing in Society.NearbyCars(car.Position, 14).Where(c => c != car && !c.Parking && c.CurrentBay < 0 && c.Status != "Giving a merging driver room"))
            {
                var source = Parking.Bays[car.CurrentBay].Position - passing.Position;
                var direction = Parking.Bays[car.CurrentBay].Direction;
                var passingDirection = passing.TargetBay >= 0 && passing.Route.Length - passing.Distance < 12
                    ? Parking.Bays[passing.TargetBay].Direction : new Point(Math.Sin(passing.Yaw), Math.Cos(passing.Yaw));
                if (Math.Abs(passingDirection.X * direction.X + passingDirection.Z * direction.Z) < .95) continue;
                var ahead = source.X * passingDirection.X + source.Z * passingDirection.Z;
                var side = Math.Abs(source.X * passingDirection.Z - source.Z * passingDirection.X);
                var committed = passing.Route.Length - passing.Distance < 12 ||
                    passing.Passed.Any(id => passing.Position.Distance(streets[id].Position) < 9);
                if (ahead > -5 && ahead < (committed ? 16 : 6.5) && side < 9)
                { desired = 0; car.Status = "Waiting for passing lane traffic"; }
            }
        foreach (var person in (autonomous ? Society.NearbyResidents(car.Position, 7) : neighbors.Take(activePeople)).Where(p => p.Crossing))
        {
            if (autonomous && car.TargetBay >= 0 && car.Distance >= car.ParkingStart) continue;
            var offset = person.Position - car.Position;
            var ahead = offset.X * forward.X + offset.Z * forward.Z;
            var lateral = Math.Abs(offset.X * forward.Z - offset.Z * forward.X);
            if (!Events.Incidents.DelayedBrake(car, person) && ahead > 0 && ahead < 5 && lateral < 1.3) { desired = 0; car.Status = "Yielding to a neighbor"; }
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
        car.Velocity = autonomous ? Math.Min(stopLimit, Society.DriverVelocity(car, forward, desired, dt)) : Approach(car.Velocity, desired, dt * (desired < car.Velocity ? 5.5 : 1.9));
        if (autonomous && car.Velocity > 0)
        {
            // The proposed position may already be turning. Share its own hull
            // across clearance checks and read other cars' current poses because
            // earlier drivers may already have moved during this tick.
            var predicted = car.Route.At(Math.Min(car.Route.Length, car.Distance + car.Velocity * dt));
            var hull = Society.VehicleHull(predicted.Position, predicted.Yaw, car.Kind);
            car.BlockedBy = -1;
            foreach (var other in Society.NearbyCars(predicted.Position, 8))
            {
                if (other == car || !Society.VehicleFootprintsOverlap(hull, Society.VehicleHull(other.Position, other.Yaw, other.Kind))) continue;
                car.BlockedBy = other.Id; car.Velocity = 0; car.Status = "Waiting for safe lane clearance";
                break;
            }
            // Through traffic must also respect the engines' reserved exits.
            var engines = Events.Incidents.Fire.Engines;
            var count = traffic + (Events.Incidents.Fire.Current == null ? 0 : engines.Count);
            for (var i = 0; i < count; i++)
            {
                var other = i < traffic ? cars[i] : engines[i - traffic];
                if (other == car || other.Pending || !other.Trip || other.ManeuverUntil <= other.Distance ||
                    !Maneuvers.CorridorHits(other, other.Distance, other.ManeuverUntil, predicted.Position, predicted.Yaw, car.Kind)) continue;
                car.BlockedBy = other.Id; car.Velocity = 0; car.Status = "Giving a parking maneuver room";
                break;
            }
            var yielding = Events.Breakdowns.ReservedForInspection(car, hull);
            if (!yielding)
                foreach (var n in Society.NearbyResidents(predicted.Position, 6))
                    if (Society.PointInsideVehicle(n.Position, hull))
                    {
                        if (Events.Incidents.DelayedBrake(car, n) && car.Velocity > .4) { Events.Incidents.StartImpact(car, n); return; }
                        yielding = true; break;
                    }
            if (yielding) { car.Velocity = 0; car.Status = "Yielding to a neighbor"; }
            if (car.Velocity > 0 && !Recovery.TrailerClear(car, car.Distance + car.Velocity * dt, predicted.Position, predicted.Yaw))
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
        if (autonomous) { Society.MoveResident(n, dt); return; }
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
                n.State = "Delivering a letter"; n.Yaw = walks[n.Node].MailYaw;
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

    /// <summary>
    /// Follows the next walking segment, checking signals, junction reservations,
    /// and conflicting traffic before entering a crossing. A resident retreating
    /// to the curb must reach it before resuming the route.
    /// </summary>
    internal void FollowWalkingPath(Resident n, double dt, bool purposeful)
    {
        if (n.Path.Count == 0) return;
        var step = n.WalkingPace * dt * (weather == "rain" ? 1.15 : 1);
        if (n.ReturningToCurb && n.Crossing)
        {
            var curb = walks[n.Node].Position; var back = curb - n.Position;
            var hurry = autonomous && TownLayout.HasSignal(n.Node / 4) &&
                TownLayout.SignalPhaseAt(n.Node / 4, elapsed) != (Math.Abs(back.X) > Math.Abs(back.Z) ? "east-west" : "north-south");
            var next = n.Position + back.Normalized * Math.Min(back.Length, hurry ? 1.35 * step : n.Pace * dt);
            n.Walking = !Society.NearbyCars(next, 6).Any(c => Society.InsideVehicle(next, c));
            n.State = hurry && n.Walking ? "Running across" : "Returning to the curb";
            if (n.Walking) { n.Position = next; n.Yaw = Math.Atan2(back.X, back.Z); }
            if (n.Position.Distance(curb) < .01) { n.Crossing = false; n.ReturningToCurb = false; }
            return;
        }
        n.ReturningToCurb = false;
        var targetId = n.Path[0]; var target = walks[targetId].Position;
        if (n.Activity == "recess" && targetId < StreetCornerCount) target = Scheduled.Recess.RecessCorner(n, target);
        var crossing = IsCrosswalk(n.Node, targetId);
        // A change of destination can replace a curb detour with a crossing.
        // Discard the old waypoints before testing admission to the road.
        if (crossing)
        {
            n.Detour.Clear();
            n.DetourGoal = null;
        }
        else if (purposeful && n.Detour.Count > 0 && WalkDetours.WalkDetour(n, target, dt)) return;
        if (purposeful && !crossing && Events.Fight.AvoidFight(n, target, dt, Police.Run, Police.WaitingFight)) return;
        if (purposeful && !crossing && NightWalks.SkirtSleeper(n, target, dt)) return;
        var delta = target - n.Position;
        var walkPhase = !crossing || !autonomous || !TownLayout.HasSignal(n.Node / 4) ||
            TownLayout.SignalPhaseAt(n.Node / 4, elapsed) == (Math.Abs(delta.X) > Math.Abs(delta.Z) ? "east-west" : "north-south");
        var running = n.Crossing && !walkPhase;
        if (running) step *= 1.35;
        else if (n.Activity == "recess" && delta.Length > .08)
        {
            step = Scheduled.Recess.ClassStep(n, delta.Normalized, step);
            if (step < .001) { n.State = "Waiting for a classmate"; return; }
        }
        if (crossing && !n.Crossing)
        {
            if (n.Activity == "recess" && Scheduled.Recess.CrossingBlocked)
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
            bool Conflicts(Car c) => !autonomous || c.Id == VehicleRecovery.Wrecker && Recovery.Dispatch is { Stage: RecoveryStage.Towing } ||
                Maneuvers.LocalTurn(c, junction) is not { } turn || Maneuvers.PedestrianSweep(c, turn, n.Position, target);
            var hasSlot = reservations.TryGetValue(junction, out var slot);
            var occupiedSlot = autonomous
                ? Society.NearbyCars(origin, 18).Any(c => OccupiesIntersection(c.Id, junction) && Conflicts(c))
                : hasSlot && OccupiesIntersection(slot.Car, junction);
            var pedestrianTurn = hasSlot && slot.VehiclesUntil <= elapsed && !occupiedSlot && slot.PedestriansUntil > elapsed;
            var carTurn = occupiedSlot || hasSlot && !autonomous && slot.VehiclesUntil > elapsed;
            var closeCar = Society.NearbyCars(origin, 12).Any(c => c.Position.Distance(origin) < 12 && c.Velocity > .8 &&
                (!pedestrianTurn || c.Passed.Contains(junction)) && Conflicts(c));
            // Give a stopped driver the next gap between groups. People who
            // already stepped off the curb keep priority until their lane clears.
            var waitLimit = !autonomous || signal ? 8 : hasSlot && slot.VehiclesUntil > elapsed ? 0 : 2.5;
            var longWaiter = Society.NearbyCars(origin, 16).Any(c => !c.Parking && !c.Broken && c.StopTime > waitLimit &&
                c.Position.Distance(origin) < (c.CurrentBay >= 0 ? 16 : 10) &&
                UpcomingStop(c) is { } stop && stop.Node == junction && SignalAllows(stop) &&
                Conflicts(c) && HasExitRoom(c, stop));
            var direction = delta.Normalized;
            if (!walkPhase) { n.State = "Waiting to cross"; return; }
            var occupied = Society.NearbyCars(n.Position, 14).Any(c => {
                if (purposeful)
                {
                    var hull = Society.VehicleHull(c.Position, c.Yaw, c.Kind); var hullOffset = hull.Center - n.Position;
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
            if (n.Activity == "recess") Scheduled.Recess.RecordCrossing();
        }
        // Admission ends the wait. A historic crossing must not disqualify a
        // pedestrian from later pavement activities after visiting a venue.
        n.WaitingCrossing = -1;
        n.Crossing = crossing;
        n.State = running ? "Running across" : crossing ? "crossing" : walks[targetId].Entrance && n.Path.Count == 1 && delta.Length < 1.4 ? Homes.DoorAction(n, targetId, true) : n.Role == "postal" ? "On the afternoon mail route" : n.Role == "dogowner" ? "Walking with Pepper" : "walking";
        n.Walking = true; n.Yaw = Math.Atan2(delta.X, delta.Z);
        // Compute the proposed step once for all nearby cars. If it is blocked
        // mid-crossing, check the whole route back to the curb before retreating.
        if (purposeful && Society.VehicleBlocksStep(n.Position, n.Position + delta.Normalized * Math.Min(delta.Length, step)))
        {
            if (crossing && n.Position.Distance(walks[n.Node].Position) > .12)
            {
                var back = walks[n.Node].Position - n.Position;
                var samples = Math.Max(1, (int)Math.Ceiling(back.Length / .15));
                var clear = true;
                for (var i = 1; i <= samples; i++)
                {
                    var point = n.Position + back * (i / (double)samples);
                    if (Society.VehicleBlocksStep(point, point)) { clear = false; break; }
                }
                n.ReturningToCurb = clear;
            }
            if (!crossing && WalkDetours.WalkDetour(n, target, dt)) return;
            n.Walking = false; n.State = "Waiting for a vehicle to clear"; return;
        }
        if (delta.Length <= step + .08)
        {
            n.Position = target; n.Node = targetId; n.Path = n.Path.Slice(1); n.Crossing = false;
            if (n.Path.Count == 0)
            {
                if (purposeful) { n.Walking = false; return; }
                if (walks[targetId].Entrance) { n.VisitStage = "entering"; n.Wait = n.ActionDuration = 1.2; n.State = "Entering the shop"; }
                else if (walks[targetId].Mailbox && n.Role == "postal") { n.Wait = n.ActionDuration = 3.5; n.State = "Delivering a letter"; n.Yaw = walks[targetId].MailYaw; }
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
    internal static double Approach(double value, double target, double amount) => value < target ? Math.Min(value + amount, target) : Math.Max(value - amount, target);
    private static double IntersectionClearance(Car car) => 2 * (StopGap + 1) / car.Cruise + car.Cruise / 3.8 + .5;
    private bool CanPlaceCar(Car car, Point position, int activeCars, int activePeople) =>
        streets.All(n => n.Position.Distance(position) > 9) &&
        (!autonomous || SceneGeometry.DistanceToParkedScenery(position) > 4.5) &&
        cars.Take(activeCars).Where(c => c != car && !c.Pending).All(c => c.Position.Distance(position) > 6) &&
        neighbors.Take(activePeople).All(n => n.Position.Distance(position) > 3);
    internal bool OccupiesIntersection(int carId, int node)
    {
        if (carId >= traffic && carId < Visitors.FirstVisitor) return false;
        var car = Visitors.RoadUser(carId);
        return !car.Pending && car.Passed.Contains(node) &&
            (car.Position.Distance(streets[node].Position) < 9 || Recovery.TailInJunction(carId, node) ||
                autonomous && car.ManeuverUntil > car.Distance &&
                car.Route.Stops.Any(s => s.Node == node && s.Distance >= car.ManeuverStart && s.Distance <= car.ManeuverUntil));
    }
    internal static Stop? UpcomingStop(Car car) =>
        car.Route.Stops.FirstOrDefault(s => s.Distance > car.Distance - 2 && s.Distance < car.Distance + 16);

    /// <summary>
    /// Checks whether another vehicle should take the next turn. Responding fire
    /// engines get priority in the queue but still need a clear path and exit.
    /// </summary>
    internal bool OlderLaneWaiter(Car car, Stop stop)
    {
        bool Responding(Car vehicle) => vehicle.Kind == "fire" && Events.Incidents.Fire.Current is { ClearAt: < 0 };
        if (Responding(car)) return false;
        // A tow needs more space than a single motor. If short cars keep
        // filling its exit at every green downstream, the pair never fits.
        // Let that lane drain while the truck waits, leaving other exits free.
        if (!TownLayout.HasSignal(stop.Node) && car.Id != VehicleRecovery.Wrecker && Recovery.Dispatch is { Stage: RecoveryStage.Towing } &&
            cars[VehicleRecovery.Wrecker] is { Trip: true, StopTime: > 8 } tow &&
            tow.StopTime > car.StopTime + .1 && !tow.Passed.Contains(stop.Node) && UpcomingStop(tow) is { } turn &&
            turn.Node == stop.Node && !Recovery.SpecialArrival(tow, turn) &&
            tow.Route.At(Maneuvers.JunctionEnd(tow, turn)).Position.Distance(car.Route.At(Maneuvers.JunctionEnd(car, stop)).Position) < 1.8 &&
            !Maneuvers.CorridorHits(tow, tow.Distance, Maneuvers.JunctionEnd(tow, turn), car.Position, car.Yaw, car.Kind))
            return true;
        // A car still parked beside this queue cannot leave until the queue
        // moves. Give older drivers already in the lane the next available gap.
        var origin = streets[stop.Node].Position;
        return Society.NearbyCars(origin, 12).Any(other =>
            other != car && other.CurrentBay < 0 && (other.StopTime > car.StopTime + .1 || Responding(other)) &&
            (!autonomous || other.Trip && !other.Parking && !other.Broken && !other.AwaitingBay) &&
            other.Position.Distance(origin) < 10 && !other.Passed.Contains(stop.Node) &&
            // A legal circuit may visit this junction twice, with different exits.
            // Test the same upcoming turn as MoveCar, never a previous visit.
            UpcomingStop(other) is { } otherStop && otherStop.Node == stop.Node &&
            SignalAllows(otherStop) && HasExitRoom(other, otherStop) &&
            (!autonomous ||
                Maneuvers.CorridorsOverlap(car, car.Distance, Maneuvers.JunctionEnd(car, stop), other, other.Distance, Maneuvers.JunctionEnd(other, otherStop)) &&
                !CrossingInUse(other, otherStop, population, false) && !Maneuvers.ManeuverBlocksJunction(other, otherStop)));
    }
    /// <summary>
    /// Checks for space beyond the junction before allowing entry. A tow needs
    /// room for both vehicles. For a final turn into a bay or a short ladder
    /// truck approach, the clearance check ends at the vehicle's stopping point.
    /// </summary>
    internal bool HasExitRoom(Car car, Stop stop)
    {
        // A coupled pair needs a full extra vehicle length beyond the
        // crosswalk. Prevent a queued truck from stranding the tail in it.
        if (car.Id == VehicleRecovery.Wrecker && Recovery.Dispatch is { Stage: RecoveryStage.Towing } &&
            !Recovery.SpecialArrival(car, stop))
        {
            var end = Math.Min(car.Route.Length, (stop.ExitDistance ?? stop.Distance + 9) + VehicleRecovery.TowGap);
            return !Visitors.ActiveRoadUsers().Any(other => other != car && other != Recovery.Dispatch.Motor &&
                Maneuvers.CorridorHits(car, car.Distance, end, other.Position, other.Yaw, other.Kind));
        }
        // The ladder truck stops short of the usual junction exit. Check the
        // remaining turn through its final pose without wrapping to the firehouse.
        var shortFireStop = car.Kind == "fire" && stop.ExitDistance >= car.Route.Length;
        if (autonomous && (car.TargetBay >= 0 || Recovery.SpecialArrival(car, stop) || shortFireStop) &&
            ReferenceEquals(car.Route.Stops[^1], stop))
            return Visitors.ActiveRoadUsers().Where(c => c != car).All(other =>
                !Maneuvers.CorridorHits(car, car.Distance, car.Route.Length, other.Position, other.Yaw, other.Kind));
        var exit = car.Route.At((stop.ExitDistance ?? stop.Distance + 9) % car.Route.Length);
        return Society.NearbyCars(exit.Position, 7).Where(c => c != car).All(other => {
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
    internal void PrepareActiveAgents(int count)
    {
        if (autonomous) { Society.PrepareSocietyPopulation(); return; }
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
