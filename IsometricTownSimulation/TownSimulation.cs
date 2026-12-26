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

    /// <summary>
    /// Creates an autonomous town at the start of the morning and schedules the opening household routines.
    /// </summary>
    /// <param name="seed">Seed for the town’s residents, vehicles, and events.</param>
    /// <param name="worker">Whether the renderer may reuse debug overlays between worker frames.</param>
    /// <returns>A town with the day cycle enabled, ready for its first snapshot.</returns>
    /// <remarks>A saved hour or a seed switch can replace the opening time before the first snapshot.</remarks>
    internal static TownSimulation CreateGame(int seed, bool worker = false) =>
        StartMorning(new TownSetupOptions(seed), worker);

    /// <summary>Creates a fresh town from the population and settings shown in the startup preview.</summary>
    /// <param name="options">Seed, active counts, resident distributions and behavior controls for this town.</param>
    /// <param name="worker">Whether the renderer may reuse debug overlays between worker frames.</param>
    /// <returns>A town with staggered household departures scheduled for the opening morning.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A setup value falls outside the menu's allowed range.</exception>
    internal static TownSimulation CreateGame(TownSetupOptions options, bool worker = false)
    {
        options.Validate();
        return StartMorning(options, worker);
    }

    /// <summary>Starts the day cycle without seeking the clock, preserving the opening household routines.</summary>
    /// <param name="options">Settings to apply before placing the residents and their vehicles.</param>
    /// <param name="worker">Whether to throttle debug updates for worker snapshots.</param>
    /// <returns>The initialized town before its first snapshot.</returns>
    private static TownSimulation StartMorning(TownSetupOptions options, bool worker)
    {
        var town = new TownSimulation(options, autonomous: true)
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
    internal const double JunctionRadius = 9;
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

    /// <summary>Finds a shortest route along the pedestrian network.</summary>
    /// <param name="start">Walking node at the start of the trip.</param>
    /// <param name="goal">Walking node at the destination.</param>
    /// <returns>Node IDs including both endpoints. The array may be shared by other routes.</returns>
    /// <exception cref="InvalidOperationException">No walking path connects the two nodes.</exception>
    internal int[] FindWalkPath(int start, int goal) => FindPath(walks, start, goal);
    internal int EntranceNode(Point point) => walks.Single(w => w.Entrance && w.Position == point).Id;
    internal double RoadRow(int index) => RoadZ[index];
    internal Point Mailbox(int house) => walks[mailboxNodes[house]].Position;
    internal double MailboxYaw(int house) => walks[mailboxNodes[house]].MailYaw;

    /// <summary>Locates the doorway closest to a position in the town.</summary>
    /// <param name="entry">World position to match against the walking network.</param>
    /// <returns>The door position and the direction facing out of the building.</returns>
    internal (Point Position, Point Outward) NearestEntrance(Point entry)
    {
        var door = walks.Where(w => w.Entrance).MinBy(w => w.Position.Distance(entry))!;
        return (door.Position, door.Outward);
    }

    internal void AddWalkNode(Node node) => walks.Add(node);
    internal void ConnectWalks(int a, int b) => Connect(walks, a, b);

    /// <summary>Finds the ends of the sidewalk block containing a doorway's approach.</summary>
    /// <param name="approach">Point on the sidewalk before any adjustment for parked cars.</param>
    /// <param name="vertical">True if the sidewalk runs along the Z axis.</param>
    /// <param name="entrance">Building or entrance to identify if the layout is invalid.</param>
    /// <returns>Two corner IDs, or the same ID twice when the approach lands on a corner.</returns>
    internal (int Before, int After) FindSidewalkCorners(Point approach, bool vertical, string entrance)
    {
        // Only the original street corners define blocks. Doors added earlier must
        // never become endpoints for a later entrance on the same sidewalk.
        var pavement = walks.Take(StreetCornerCount).Where(n => vertical
            ? Math.Abs(n.Position.X - approach.X) < .01 : Math.Abs(n.Position.Z - approach.Z) < .01).ToArray();
        double Along(Node n) => vertical ? n.Position.Z : n.Position.X;
        var coordinate = vertical ? approach.Z : approach.X;
        var before = pavement.Where(n => Along(n) <= coordinate).MaxBy(Along);
        var after = pavement.Where(n => Along(n) >= coordinate).MinBy(Along);

        // Two different corners of one junction would put the entrance across a road.
        if (before is null || after is null ||
            before != after && (!before.Edges.Contains(after.Id) || before.Id / 4 == after.Id / 4))
            throw new InvalidOperationException($"{entrance} must connect to its own sidewalk block.");
        return (before.Id, after.Id);
    }

    /// <summary>Reserves a junction for a vehicle, followed by a window for pedestrians to enter.</summary>
    /// <param name="node">Street node identifying the junction.</param>
    /// <param name="car">ID of the vehicle claiming the junction.</param>
    /// <param name="until">Elapsed simulation time in seconds when the vehicle window ends.</param>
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

    /// <summary>
    /// Adds one fixed step to elapsed time and advances the town hour if the day cycle is enabled.
    /// </summary>
    internal void AdvanceFixedClock()
    {
        elapsed += FixedStep;
        AdvanceClock(FixedStep);
    }

    /// <summary>Checks whether a walking edge crosses a road at a junction.</summary>
    /// <param name="from">Walking node at the start of the edge.</param>
    /// <param name="to">Adjacent walking node at the end of the edge.</param>
    /// <returns>True for a marked crossing. Sidewalks around the end of a street return false.</returns>
    internal bool IsCrosswalk(int from, int to)
    {
        if (from == to || from >= StreetCornerCount || from / 4 != to / 4) return false;
        // Edges run clockwise. The last one joins corner 3 to corner 0.
        return crosswalks[Math.Abs(from - to) == 3 ? Math.Max(from, to) : Math.Min(from, to)];
    }
    private static readonly string[] Names = ["Arthur", "Eleanor", "Walter", "Dorothy", "Henry", "Margaret", "George", "Ruth", "Edward", "Betty", "Frank", "Alice", "James", "Helen", "William", "Clara", "Robert", "Mary", "Thomas", "Florence", "Charles", "Virginia", "Joseph", "Frances"];
    private static readonly string[] Surnames = ["Miller", "Bennett", "Harris", "Wilson", "Cooper", "Anderson", "Whitman", "Ellis", "Parker", "Sullivan"];
    private static readonly string[] Roles = ["newsboy", "sweeper", "mechanic", "officer", "gardener", "seated", "seated", "hopscotch", "chase", "chase", "dogowner", "postal"];
    private static readonly Point[] Workplaces = [new(-12, 26.8), new(-25.5, 10.5), new(38, 35), new(-14.6, 15), new(10.5, 10.5), new(-12, 38.5), new(-11, 39.6), new(25.1, 4), new(4.5, 7.75), new(9.5, 7.75), new(-14.7, -14.7), new(14.8, -27)];

    /// <summary>
    /// Builds the road and walking networks, creates the fleet and residents,
    /// and initializes household routines in autonomous mode.
    /// </summary>
    /// <param name="seed">Seed used to reproduce the initial population, routes, and event sequences.</param>
    /// <param name="autonomous">
    /// True to run resident decisions and scheduled events on the expanded map.
    /// False to use the original map with scripted routines and looping traffic.
    /// </param>
    /// <exception cref="InvalidOperationException">A stop cannot join its sidewalk block or a vehicle cannot be placed on the original map.</exception>
    public TownSimulation(int seed = 1946, bool autonomous = false) : this(new TownSetupOptions(seed), autonomous) { }

    /// <summary>Constructs the map and applies the active counts before assigning homes and parking.</summary>
    /// <param name="options">The seed and, in autonomous mode, initial population and behavior settings.</param>
    /// <param name="autonomous">Whether to generate the expanded district and resident decision model.</param>
    private TownSimulation(TownSetupOptions options, bool autonomous)
    {
        var seed = options.Seed;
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
        if (autonomous)
        {
            traffic = lastTraffic = options.Traffic;
            population = lastPopulation = options.People;
        }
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
            var vertical = Math.Abs(outward.X) > .5;
            var approach = vertical ? new Point(nearest.Position.X, p.Z) : new Point(p.X, nearest.Position.Z);
            var (before, after) = FindSidewalkCorners(approach, vertical, "A storefront entrance");
            var approachId = walks.Count;
            walks.Add(new(approachId, approach));
            Connect(walks, before, approachId);
            if (after != before) Connect(walks, after, approachId);
            walks.Add(new(walks.Count, p, true) { Outward = outward }); Connect(walks, approachId, walks.Count - 1);
        }
        ConnectSquarePaths();
        // Follow the curb behind Miller’s. The middle of the block is occupied
        // by the workshop and can hold a disabled vehicle for several hours.
        var (westBay, eastBay) = FindSidewalkCorners(new(33, 25.1), false, "Workshop");
        walks[westBay].Edges.Remove(eastBay);
        walks[eastBay].Edges.Remove(westBay);
        var bypass = walks.Count;
        walks.Add(new(bypass, new(26.45, 24.32)));
        walks.Add(new(bypass + 1, new(39.55, 24.32)));
        ConnectWalks(westBay, bypass);
        ConnectWalks(bypass, bypass + 1);
        ConnectWalks(bypass + 1, eastBay);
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
        for (var i = 0; i < (autonomous ? TownSetupOptions.MaxTraffic : 24); i++)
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
        for (var i = 0; i < (autonomous ? TownSetupOptions.MaxPeople : 72); i++)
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
            foreach (var cottage in TownLayout.CottageSites)
            {
                var gate = new Node(walks.Count, cottage.Gate) { Outward = cottage.Outward };
                AddCottageStop(gate);
                walks.Add(new(walks.Count, cottage.Door, true) { Outward = cottage.Outward });
                Connect(walks, gate.Id, walks.Count - 1);
            }
            foreach (var point in TownLayout.CottageRefuges)
                AddCottageStop(new(walks.Count, point) { Outward = new(-1, 0) });
            Society.Initialize(options);
        }
        else SceneGeometry.IndexWalkingObstacles();
    }

    /// <summary>Connects the square's promenades and the sidewalk behind the newsstand.</summary>
    private void ConnectSquarePaths()
    {
        int Path(double x, double z, params int[] links)
        {
            var id = walks.Count;
            walks.Add(new(id, new(x, z)));
            foreach (var link in links) ConnectWalks(link, id);
            return id;
        }

        int Corner(double x, double z)
        {
            var nearest = walks.Take(StreetCornerCount).MinBy(n => n.Position.Distance(new(x, z)))!;
            return Path(x, z, nearest.Id);
        }

        // Shift the two through paths into the gap between the clock and fountain.
        var topLeft = Corner(-12, -12.6);
        var topRight = Corner(12, -12.6);
        var bottomLeft = Corner(-12, 12);
        var bottomRight = Corner(12, 12);
        var top = Path(-2.1, -12.6, topLeft, topRight);
        var bottom = Path(-2.1, 12, bottomLeft, bottomRight);
        var clock = Path(-2.1, -9, top);
        var stage = Path(12, -9, topRight);
        var left = Path(-12, -2.75, topLeft);
        var right = Path(12, -2.75, stage);
        Path(-2.1, -2.75, left, right, clock, bottom);
        Path(-12, 4, left, bottomLeft);
        var eastBenches = Path(12, 4, right, bottomRight);

        // Viewing points and stage entrances are spurs, so passersby stay off the stage.
        Path(-7, -9, clock);
        Path(5, 4, eastBenches);
        // The eastern pair of musicians can enter between the side posts, clear of the audience.
        Path(9.5, -8.7, stage);
        var aisle = Path(9.6, -7, stage);
        var opening = Path(7.5, -7, aisle);
        Path(7.5, -8, opening);

        // Replace the straight block through the kiosk with the clear strip beside the diner.
        var (west, east) = FindSidewalkCorners(new(-12, 25.1), false, "Corner Newsstand");
        walks[west].Edges.Remove(east);
        walks[east].Edges.Remove(west);
        var counter = Path(-14.9, 26.8, west);
        var papers = Path(-12, 26.8, counter);
        var turn = Path(-9.4, 26.8, papers);
        Path(-9.4, 25.1, turn, east);
    }

    /// <summary>
    /// Links a cottage gate, mail stop, or refuge to both ends of a sidewalk segment
    /// while keeping the through path open.
    /// </summary>
    /// <param name="stop">New walking node with its position and outward direction set.</param>
    /// <exception cref="InvalidOperationException">The stop does not lie between connected nodes on a single sidewalk block.</exception>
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

    /// <summary>Starts a fire at the selected apartment building, including a vacant one.</summary>
    /// <param name="buildingId">Apartment court identifier from the town layout, such as <c>home-3</c>.</param>
    /// <returns>
    /// True if the response starts. An unknown building, disabled intelligence,
    /// or a crew already on a call prevents dispatch.
    /// </returns>
    public bool StartApartmentFire(string buildingId) => Events.StartApartmentFire(buildingId);

    /// <summary>Checks that a scene is still live before pausing the town at its current location.</summary>
    /// <param name="id">Moment identifier from a snapshot or the event bulletin.</param>
    /// <returns>Camera target and scene details, or <see langword="null"/> if the scene is unavailable.</returns>
    public MomentVisit? PauseForMoment(string id) => Moments.PauseForMoment(id);

    /// <summary>Resolves a resident’s activity pose, giving emergencies priority.</summary>
    /// <param name="id">Zero-based resident ID.</param>
    /// <returns>The pose, or <see langword="null"/> for an inactive or unknown resident or ordinary movement.</returns>
    public ActivityPose? GetActivity(int id) => ActivityLocations.GetActivity(id);

    /// <summary>Evaluates venue availability for the current hour, weather, and population.</summary>
    /// <returns>Place schedules, or an empty array when resident intelligence is disabled.</returns>
    public PlaceHours[] GetPlaceHours() => ActivityLocations.GetPlaceHours();

    /// <summary>Builds an inspection report from current decisions and physical activity.</summary>
    /// <param name="id">Entity identifier in the form <c>person-12</c> or <c>car-3</c>.</param>
    /// <param name="detailed">Whether to include the full inspector sections.</param>
    /// <param name="graph">Whether a compact resident report should include the decision graph.</param>
    /// <returns>The report, or <see langword="null"/> if the ID is unrecognized or intelligence is disabled.</returns>
    public InspectorReport? Inspect(string id, bool detailed = true, bool graph = false) => Society.Inspect(id, detailed, graph);

    /// <summary>Serializes resident memories, relationships, decisions, and the simulation clock.</summary>
    /// <returns>A JSON save for this seed and town capacity, or an empty string when intelligence is disabled.</returns>
    public string ExportMemory() => Society.ExportMemory();

    /// <summary>Combines the town’s incident history with scheduled scenes and emergency reports.</summary>
    /// <returns>Bulletin entries with current locations, or an empty array when intelligence is disabled.</returns>
    public SocietyIncident[] GetIncidents() => Society.GetIncidents();

    /// <summary>
    /// Restores resident memories and time, then rebuilds temporary routines using the current town settings.
    /// Has no effect when intelligence is disabled.
    /// </summary>
    /// <param name="json">Memory JSON exported from a town with the same seed and resident and vehicle capacities.</param>
    /// <exception cref="InvalidDataException">The save is malformed, incompatible, or fails validation.</exception>
    public void ImportMemory(string json) => Society.ImportMemory(json);

    /// <summary>
    /// Sets the camera location used to space out decision updates for distant residents.
    /// Ignores the update if either coordinate is nonfinite.
    /// </summary>
    /// <param name="x">World X coordinate of the camera target.</param>
    /// <param name="z">World Z coordinate of the camera target.</param>
    public void SetFocus(double x, double z) => Society.SetFocus(x, z);

    /// <summary>
    /// Advances the town with a crowd count callback for each autonomous step.
    /// The original simulation runs synchronously without invoking the callback.
    /// </summary>
    /// <param name="realSeconds">Real time since the last frame, clamped to 0 through 0.35 seconds before scaling by speed.</param>
    /// <param name="calculateCrowding">
    /// Receives an array of observations it may retain. Return one count from 0 through 9 per resident ID,
    /// including inactive residents, or <see langword="null"/> to calculate counts locally.
    /// </param>
    /// <returns>A task whose result is the snapshot after all complete steps.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="calculateCrowding"/> is null.</exception>
    /// <exception cref="ArgumentException">The callback returned the wrong number of counts or a count outside the allowed range.</exception>
    /// <exception cref="InvalidOperationException">A previous step is still waiting for its crowd counts.</exception>
    public Task<Snapshot> AdvanceParallel(double realSeconds, Func<AgentObservation[], Task<int[]?>> calculateCrowding) =>
        Society.AdvanceParallel(realSeconds, calculateCrowding);

    /// <summary>Applies a town control and updates any affected schedules, trips, or active residents.</summary>
    /// <param name="key">
    /// Control name, such as <c>time</c>, <c>speed</c>, <c>people</c>, or <c>weather</c>. Unknown names are ignored.
    /// </param>
    /// <param name="value">
    /// The control’s new value. Time uses decimal hours, speed is a multiplier,
    /// and population and traffic are counts limited to the available residents and vehicles.
    /// </param>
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
            case "randomness" or "baseRecall" or "travelVariation" or "sociability" or "eventFrequency":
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
    /// <param name="newHour">New time of day in decimal hours.</param>
    /// <param name="preserveTrips">Whether to retain active incidents and outside traffic during the clock change.</param>
    private void SeekClock(double newHour, bool preserveTrips = false)
    {
        if (autonomous && !preserveTrips && newHour % 24 != hour % 24)
        {
            Events.Incidents.Reset();
            Visitors.ResetOutsideTraffic(clockSeek: true);
        }
        hour = newHour;
        Pepper.Reset();
        Homes.BeginClockChange();
        Schedule.RequestRefresh();
    }

    /// <summary>
    /// Advances the day cycle at one town minute per simulation second, wrapping at midnight.
    /// Snaps rounding errors at minute boundaries so scheduled events start on time.
    /// </summary>
    /// <param name="seconds">Simulation seconds after applying the speed multiplier.</param>
    private void AdvanceClock(double seconds)
    {
        if (!dayCycle) return;
        // Snap only floating-point noise at minute boundaries. This keeps a
        // 20-tick minute from delaying openings or midnight by one frame.
        var minutes = hour * 60 + seconds * TownHoursPerSecond * 60;
        var nearest = Math.Round(minutes);
        if (Math.Abs(minutes - nearest) < 1e-9) minutes = nearest;
        if (autonomous && hour < 24 && minutes >= 1440) Brain.NextRoutineDay();
        hour = minutes / 60 % 24;
    }

    /// <summary>Applies the original map's overnight reduction in pedestrian activity.</summary>
    private int ActivePopulation() =>
        hour < 5.5 || hour > 21 ? (int)Math.Ceiling(population * .45) : population;

    /// <summary>
    /// Advances the simulation and returns the current town snapshot.
    /// A paused town still produces a snapshot without advancing time.
    /// </summary>
    /// <param name="realSeconds">
    /// Elapsed real time, clamped to 0 through 0.35 seconds before applying the speed multiplier.
    /// </param>
    /// <returns>The current clock, weather, and entity poses, with additional scene data in autonomous mode.</returns>
    /// <exception cref="InvalidOperationException">A parallel step is still waiting for its crowd counts.</exception>
    public Snapshot Advance(double realSeconds)
    {
        if (autonomous) return Society.Advance(realSeconds);
        var dt = paused ? 0 : Math.Clamp(realSeconds, 0, .35) * speed;
        // A paused clock edit still changes the headcount. A running frame can
        // cross the morning or evening boundary during any of its slices.
        var count = ActivePopulation();
        PrepareActiveAgents(count);
        var steps = (int)Math.Ceiling(dt / .1);
        for (var step = 0; step < steps; step++)
        {
            var slice = dt / steps;
            elapsed += slice;
            AdvanceClock(slice);
            count = ActivePopulation();
            PrepareActiveAgents(count);
            foreach (var neighbor in neighbors.Take(count)) MoveNeighbor(neighbor, slice);
            foreach (var car in cars.Take(traffic).Where(c => !c.Pending)) MoveCar(car, slice, count);
        }
        return new(hour, elapsed, weather, paused, speed,
            cars.Select(c => new CarPose(c.Id, c.Kind, c.Position.X, c.Position.Z, c.Yaw, c.Velocity, c.Status, c.Id < traffic && !c.Pending, c.Turn)).ToArray(),
            neighbors.Select(n => new ResidentPose(n.Id, n.Name, n.Role, n.Female, n.Position.X, n.Position.Z, n.Yaw, n.State, n.Phase, n.Id < count, n.Walking, n.VisitStage == "inside", n.ActionProgress)).ToArray());
    }

    /// <summary>
    /// Checks whether pedestrians have priority over the vehicle's path.
    /// In autonomous mode a waiting pedestrian must still be headed for this
    /// crossing and have permission to enter it during the pedestrian phase.
    /// </summary>
    /// <param name="car">Vehicle requesting entry.</param>
    /// <param name="stop">Upcoming junction and approach along the vehicle’s route.</param>
    /// <param name="activePeople">Number of residents to check when the original map is in use.</param>
    /// <param name="pedestrianTurn">Whether the current reservation window admits waiting pedestrians.</param>
    /// <returns>True if the driver must yield to the crossing.</returns>
    internal bool CrossingInUse(Car car, Stop stop, int activePeople, bool pedestrianTurn)
    {
        var node = stop.Node;
        if (!autonomous && pedestrianTurn) return true;
        var nearby = autonomous ? Society.NearbyResidents(streets[node].Position, 12) : neighbors.Take(activePeople);
        foreach (var n in nearby)
        {
            if (n.Node / 4 != node) continue;
            if (!n.Crossing && (!pedestrianTurn || n.State != "Waiting to cross" || n.Path.Count == 0 || n.WaitingCrossing != n.Path[0])) continue;
            if (!n.Crossing && TownLayout.HasSignal(node))
            {
                var horizontal = Math.Abs(walks[n.WaitingCrossing].Position.X - walks[n.Node].Position.X) > .5;
                if (TownLayout.SignalPhaseAt(node, elapsed) != (horizontal ? "east-west" : "north-south")) continue;
            }
            // After the reserved crossing window, only walks that intersect
            // the driver's remaining turn need to hold the junction on either map.
            if ((!autonomous || !Events.Incidents.DelayedBrake(car, n)) &&
                Maneuvers.PedestrianConflict(car, stop, n)) return true;
        }
        return false;
    }

    /// <summary>
    /// Advances a vehicle along its route subject to signals, junction priority,
    /// and pedestrian crossings. In autonomous mode the proposed movement must
    /// also clear nearby vehicles and reserved maneuvers.
    /// </summary>
    /// <param name="car">Vehicle whose route progress, pose, speed, and junction reservations may change.</param>
    /// <param name="dt">Duration of this movement step in simulation seconds.</param>
    /// <param name="activePeople">Number of pedestrians to consider on the original map.</param>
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
        var forward = Point.FromYaw(car.Yaw);
        foreach (var other in Society.NearbyCars(car.Position, 6))
        {
            if (other == car) continue;
            if (autonomous && car.ManeuverUntil > car.Distance) continue;
            var offset = other.Position - car.Position;
            var ahead = offset.Dot(forward);
            var lateral = Math.Abs(offset.Cross(forward));
            if (ahead > 0 && ahead < 6 && lateral < 1.5 && Math.Cos(other.Yaw - car.Yaw) > .5)
            {
                desired = Math.Min(desired, Math.Max(0, (ahead - Society.FollowingDistance(car, other)) * 1.8));
                car.Status = "Following traffic";
            }
        }
        if (autonomous && car.ManeuverUntil <= car.Distance && car.CurrentBay < 0 && !InGrantedJunction(car))
            foreach (var merging in Society.NearbyCars(car.Position, 16).Where(c => c != car && c.Trip && c.CurrentBay >= 0 && c.ManeuverUntil > c.Distance))
            {
                var bay = Parking.Bays[merging.CurrentBay];
                if (Math.Abs(forward.Dot(bay.Direction)) < .95) continue;
                var join = bay.Exit - car.Position;
                var source = bay.Position - car.Position;
                var ahead = source.Dot(forward);
                var lateral = Math.Abs(join.Cross(forward));
                if (ahead > 6.5 && ahead < 16 && lateral < 4.5)
                { desired = 0; car.Status = "Giving a merging driver room"; car.BlockedBy = merging.Id; }
            }
        if (autonomous && car.ManeuverUntil <= car.Distance && car.CurrentBay >= 0 && car.Position.Distance(Parking.Bays[car.CurrentBay].Position) < 4)
            foreach (var passing in Society.NearbyCars(car.Position, 14).Where(c => c != car && !c.Parking && c.CurrentBay < 0 && c.Status != "Giving a merging driver room"))
            {
                var source = Parking.Bays[car.CurrentBay].Position - passing.Position;
                var direction = Parking.Bays[car.CurrentBay].Direction;
                var passingDirection = passing.TargetBay >= 0 && passing.Route.Length - passing.Distance < 12
                    ? Parking.Bays[passing.TargetBay].Direction : Point.FromYaw(passing.Yaw);
                if (Math.Abs(passingDirection.Dot(direction)) < .95) continue;
                var ahead = source.Dot(passingDirection);
                var side = Math.Abs(source.Cross(passingDirection));
                var committed = passing.Route.Length - passing.Distance < 12 || InGrantedJunction(passing);
                if (ahead > -5 && ahead < (committed ? 16 : 6.5) && side < 9)
                { desired = 0; car.Status = "Waiting for passing lane traffic"; }
            }
        foreach (var person in (autonomous ? Society.NearbyResidents(car.Position, 7) : neighbors.Take(activePeople)).Where(p => p.Crossing))
        {
            if (autonomous && car.TargetBay >= 0 && car.Distance >= car.ParkingStart) continue;
            var offset = person.Position - car.Position;
            var ahead = offset.Dot(forward);
            var lateral = Math.Abs(offset.Cross(forward));
            if (!Events.Incidents.DelayedBrake(car, person) && ahead > 0 && ahead < 5 && lateral < 1.3) { desired = 0; car.Status = "Yielding to a neighbor"; }
        }
        if (!autonomous && (car.Parking || (car.Kind == "sedan" && car.Id % 4 == 0 && elapsed > car.NextPark && node is null && streets.All(n => n.Position.Distance(car.Position) > JunctionRadius))))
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

    /// <summary>
    /// Builds a looping route through four randomly chosen corners, with lane offsets,
    /// curved turns, and a stop for each junction.
    /// </summary>
    /// <param name="car">Vehicle receiving the route. Its ID determines the direction around the loop.</param>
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

    /// <summary>
    /// Updates a resident’s scripted routine, shop visit, or walk on the original map.
    /// Delegates movement to the resident’s current intent in autonomous mode.
    /// </summary>
    /// <param name="n">Resident whose pose and activity state are updated.</param>
    /// <param name="dt">Duration of the step in simulation seconds.</param>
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
                // Stay on the strip of lawn between the bench and the raised flower beds.
                var a = n.Phase * .8 + n.Id * 1.7;
                n.Position = new(7 + Math.Sin(a) * 2.5, 7.75 + Math.Cos(a) * .8);
                n.Yaw = Math.Atan2(Math.Cos(a) * 2.5, -Math.Sin(a) * .8);
                n.State = "chasing"; n.Walking = true; return;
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
    /// <param name="n">Resident whose next waypoint, crossing state, and pose are updated.</param>
    /// <param name="dt">Simulation seconds available for this segment.</param>
    /// <param name="purposeful">
    /// True to check detours and leave arrival actions to the resident’s current task.
    /// False to start a scripted visit, delivery, or wait on arrival.
    /// </param>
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
            n.Walking = SceneGeometry.WalkingPathClear(n.Position, next) && !Society.VehicleBlocksStep(n.Position, next);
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
        var signal = crossing && autonomous && TownLayout.HasSignal(n.Node / 4);
        var walkPhase = !signal ||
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
            // Start the wait even on red. Only a walker allowed to step off
            // the curb needs to look for conflicting traffic.
            if (!walkPhase || TrafficBlocksCrossing(n, target, signal) || CrosswalkOccupied(n.Position, delta, purposeful))
            {
                n.State = "Waiting to cross";
                return;
            }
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
        var arrived = delta.Length <= step + .08;
        var proposed = arrived ? target : n.Position + delta.Normalized * step;
        if (!SceneGeometry.WalkingPathClear(n.Position, proposed))
        {
            if (!crossing && WalkDetours.WalkDetour(n, target, dt)) return;
            n.Walking = false; n.State = "Waiting for a clear path"; return;
        }
        if (purposeful && Society.VehicleBlocksStep(n.Position, proposed))
        {
            if (crossing && n.Position.Distance(walks[n.Node].Position) > .12)
            {
                var curb = walks[n.Node].Position;
                n.ReturningToCurb = SceneGeometry.WalkingPathClear(n.Position, curb) &&
                    !Society.VehicleBlocksStep(n.Position, curb);
            }
            if (!crossing && WalkDetours.WalkDetour(n, target, dt)) return;
            n.Walking = false; n.State = "Waiting for a vehicle to clear"; return;
        }
        if (arrived)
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
        else n.Position = proposed;
    }

    /// <summary>Checks junction priority and turning traffic before a pedestrian leaves the curb.</summary>
    private bool TrafficBlocksCrossing(Resident n, Point target, bool signal)
    {
        var junction = n.Node / 4;
        var origin = streets[junction].Position;
        var hasSlot = reservations.TryGetValue(junction, out var slot);

        // A turn on the far side of the junction can leave this crossing free.
        bool Conflicts(Car car) => !autonomous || car.Id == VehicleRecovery.Wrecker && Recovery.Dispatch is { Stage: RecoveryStage.Towing } ||
            Maneuvers.LocalTurn(car, junction) is not { } turn || Maneuvers.PedestrianSweep(car, turn, n.Position, target);

        // Keep the search windows distinct. Emergency vehicles can move
        // between the spatial index update and the pedestrian's turn.
        if (autonomous)
        {
            foreach (var car in Society.NearbyCars(origin, 18))
                if (OccupiesIntersection(car.Id, junction) && Conflicts(car)) return true;
        }
        else if (hasSlot && (slot.VehiclesUntil > elapsed || OccupiesIntersection(slot.Car, junction))) return true;

        var pedestrianTurn = hasSlot && slot.VehiclesUntil <= elapsed && slot.PedestriansUntil > elapsed;
        foreach (var car in Society.NearbyCars(origin, 12))
            if (car.Position.Distance(origin) < 12 && car.Velocity > .8 &&
                (!pedestrianTurn || car.Passed.Contains(junction)) && Conflicts(car)) return true;
        if (pedestrianTurn) return false;

        // Give a stopped driver the next gap between groups if the exit is clear.
        var waitLimit = !autonomous || signal ? 8 : hasSlot && slot.VehiclesUntil > elapsed ? 0 : 2.5;
        foreach (var car in Society.NearbyCars(origin, 16))
            if (!car.Parking && !car.Broken && car.StopTime > waitLimit &&
                car.Position.Distance(origin) < (car.CurrentBay >= 0 ? 16 : 10) &&
                UpcomingStop(car) is { } stop && stop.Node == junction && SignalAllows(stop) &&
                Conflicts(car) && HasExitRoom(car, stop)) return true;
        return false;
    }

    /// <summary>Projects each nearby vehicle onto the length and width of the proposed walk.</summary>
    private bool CrosswalkOccupied(Point position, Point delta, bool purposeful)
    {
        var direction = delta.Normalized;
        var distance = delta.Length;
        // Scripted walks use the original centered footprint. Autonomous
        // residents allow extra room at both ends of the actual vehicle.
        var margin = purposeful ? .2 : 0;
        foreach (var car in Society.NearbyCars(position, 14))
        {
            var hull = Society.VehicleHull(car.Position, car.Yaw, car.Kind);
            var offset = (purposeful ? hull.Center : car.Position) - position;
            var length = purposeful ? hull.Length : 2.3;
            var width = purposeful ? hull.Width : 1.05;
            var along = offset.Dot(direction);
            var across = Math.Abs(offset.Cross(direction));
            var facing = Math.Abs(hull.Forward.Dot(direction));
            var side = Math.Abs(hull.Side.Dot(direction));
            if (along > -(length * facing + width * side + margin) &&
                along < distance + length * facing + width * side + margin &&
                across < length * side + width * facing + .2) return true;
        }
        return false;
    }

    /// <summary>
    /// Uses A* with straight-line distance to find a shortest route through the town.
    /// Autonomous towns cache routes separately for streets and sidewalks.
    /// </summary>
    /// <param name="graph">Street or walking network, indexed by node ID.</param>
    /// <param name="start">Origin node ID in this network.</param>
    /// <param name="goal">Destination node ID in the same network.</param>
    /// <returns>Ordered node IDs including both endpoints. Treat the returned array as read-only.</returns>
    /// <exception cref="InvalidOperationException">The destination is unreachable from the origin.</exception>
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

    /// <summary>Estimates how long to reserve a junction for a vehicle starting from the stop line.</summary>
    /// <param name="car">Vehicle whose cruising speed determines the travel and acceleration allowance.</param>
    /// <returns>Clearance time in simulation seconds, including a safety margin.</returns>
    private static double IntersectionClearance(Car car) => 2 * (StopGap + 1) / car.Cruise + car.Cruise / 3.8 + .5;

    /// <summary>Checks whether a vehicle can join traffic away from junctions and other road users.</summary>
    /// <param name="car">Vehicle being placed, excluded from the clearance check.</param>
    /// <param name="position">Proposed world position along its route.</param>
    /// <param name="activeCars">Number of initial fleet entries to check, excluding pending vehicles.</param>
    /// <param name="activePeople">Number of initial resident entries to check.</param>
    /// <returns>True if the position meets the spacing limits for this map.</returns>
    internal bool CanPlaceCar(Car car, Point position, int activeCars, int activePeople) =>
        streets.All(n => n.Position.Distance(position) > JunctionRadius) &&
        (!autonomous || SceneGeometry.DistanceToParkedScenery(position) > 4.5) &&
        cars.Take(activeCars).Where(c => c != car && !c.Pending).All(c => c.Position.Distance(position) > 6) &&
        neighbors.Take(activePeople).All(n => n.Position.Distance(position) > 3);

    /// <summary>Tests the vehicle's position inside any junction it has permission to cross.</summary>
    internal bool InGrantedJunction(Car car)
    {
        foreach (var node in car.Passed)
            if (car.Position.Distance(streets[node].Position) < JunctionRadius) return true;
        return false;
    }

    /// <summary>Releases grants only after the vehicle, tow and reserved maneuver have cleared.</summary>
    internal void ReleaseClearedJunctions(Car car) =>
        car.Passed.RemoveWhere(node => !OccupiesIntersection(car.Id, node));

    /// <summary>
    /// Checks whether a vehicle still holds a junction, including any trailer or reserved maneuver.
    /// </summary>
    /// <param name="carId">Road user ID, including visiting and emergency vehicles.</param>
    /// <param name="node">Street node identifying the junction.</param>
    /// <returns>True while the admitted vehicle, tow, or maneuver still occupies the junction.</returns>
    internal bool OccupiesIntersection(int carId, int node)
    {
        if (carId >= traffic && carId < Visitors.FirstVisitor) return false;
        var car = Visitors.RoadUser(carId);
        return !car.Pending && car.Passed.Contains(node) &&
            (car.Position.Distance(streets[node].Position) < JunctionRadius || Recovery.TailInJunction(carId, node) ||
                autonomous && car.ManeuverUntil > car.Distance &&
                car.Route.Stops.Any(s => s.Node == node && s.Distance >= car.ManeuverStart && s.Distance <= car.ManeuverUntil));
    }

    /// <summary>Locates the next route stop within the approach window, including a small overrun.</summary>
    /// <param name="car">Vehicle whose current route distance anchors the search.</param>
    /// <returns>The first matching stop in route order, or <see langword="null"/> if none is nearby.</returns>
    internal static Stop? UpcomingStop(Car car) =>
        car.Route.Stops.FirstOrDefault(s => s.Distance > car.Distance - 2 && s.Distance < car.Distance + 16);

    /// <summary>
    /// Checks whether another vehicle should take the next turn. Responding fire
    /// engines get priority in the queue but still need a clear path and exit.
    /// </summary>
    /// <param name="car">Vehicle requesting the next available gap.</param>
    /// <param name="stop">Junction and turn the vehicle is about to take.</param>
    /// <returns>True if another driver has priority over this movement.</returns>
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
    /// <param name="car">Vehicle seeking clearance, including its tow when applicable.</param>
    /// <param name="stop">Upcoming turn and exit distance on the vehicle’s route.</param>
    /// <returns>True when the vehicle has enough space to leave the junction or reach its final stop.</returns>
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
        var forward = Point.FromYaw(exit.Yaw);
        return Society.NearbyCars(exit.Position, 7).Where(c => c != car).All(other => {
            var offset = other.Position - exit.Position;
            var ahead = offset.Dot(forward);
            var lateral = Math.Abs(offset.Cross(forward));
            return ahead <= -4.5 || ahead >= 4.5 || lateral >= 1.8 || Math.Cos(other.Yaw - exit.Yaw) <= .5;
        });
    }
    private static bool InsideCar(Point point, Car car)
    {
        var offset = point - car.Position;
        var forward = Point.FromYaw(car.Yaw);
        return Math.Abs(offset.Dot(forward)) < 2.5 &&
            Math.Abs(offset.Cross(forward)) < 1.25;
    }

    /// <summary>
    /// Places newly active vehicles where they fit and moves returning pedestrians out of occupied crossings.
    /// Vehicles without a safe starting position remain pending.
    /// </summary>
    /// <param name="count">Active pedestrian count on the original map. Autonomous towns use the configured population.</param>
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

    /// <summary>Checks the current signal phase for a vehicle’s approach.</summary>
    /// <param name="stop">Junction and direction of travel on the approaching lane.</param>
    /// <returns>True when the approach has a green light or no signal applies.</returns>
    internal bool SignalAllows(Stop stop) => !autonomous || !TownLayout.HasSignal(stop.Node) ||
        TownLayout.SignalPhaseAt(stop.Node, elapsed) == (stop.EastWest ? "east-west" : "north-south");
}
