using IsometricTownSimulation.Activities;
using IsometricTownSimulation.Events;
using IsometricTownSimulation.Events.Scheduled;
using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Housing;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Intelligence.Perception;
using IsometricTownSimulation.Layouts;
using IsometricTownSimulation.Services.Fuel;
using IsometricTownSimulation.Services.Police;
using IsometricTownSimulation.Snapshots;
using IsometricTownSimulation.Transportation.Commuting;
using IsometricTownSimulation.Transportation.Parking;
using IsometricTownSimulation.Transportation.Rail;
using IsometricTownSimulation.Transportation.Recovery;
using IsometricTownSimulation.Transportation.Roads;
using IsometricTownSimulation.Transportation.Vehicles;
using static IsometricTownSimulation.TownSimulation;
using PhysicalTrainSchedule = IsometricTownSimulation.Transportation.Rail.TrainSchedule;

namespace IsometricTownSimulation.Residents;

/// <summary>
/// Runs the fixed-step simulation for autonomous residents. Each step samples the town before decisions,
/// then moves residents and vehicles and prepares their shared snapshot.
/// </summary>
internal sealed class Society(TownSimulation town)
{
    private IntelligenceWorld? intelligence;
    private double motionRemainder;
    private double cognitiveRandomness = IntelligenceWorld.DefaultRandomness, cognitiveSociability = 1, cognitiveEvents = 1;
    private double baseRecall = IntelligenceWorld.DefaultBaseRecall, travelVariation = IntelligenceWorld.DefaultTravelVariation;
    private readonly SpatialCells<Car> carCells = new();
    private bool hasYieldingDriver;
    private readonly SpatialCells<Resident> residentCells = new();
    // These fixed-capacity value buffers belong to this town. No published snapshot
    // or public callback may retain a reference to the slots we overwrite next tick.
    private AgentSample[] observedPeople = [];
    private VehicleSample[] observedVehicles = [];
    private AgentObservation[]? callbackObservations;
    private double[]? crowdingTriples;
    private bool awaitingCrowding;
    private const double CellSize = SpatialCells<Car>.Size;

    internal IntelligenceWorld? Intelligence => intelligence;
    internal double EventFrequency => cognitiveEvents;
    internal bool HasYieldingDriver => hasYieldingDriver;

    /// <summary>Keeps the town’s behavior settings in sync with the decision model across memory loads.</summary>
    /// <param name="key">Name of the decision, sociability, or event frequency control.</param>
    /// <param name="setting">Numeric control value to retain and forward to the decision model.</param>
    internal void Configure(string key, double setting)
    {
        switch (key)
        {
            case "randomness": cognitiveRandomness = setting; break;
            case "baseRecall": baseRecall = setting; break;
            case "travelVariation": travelVariation = setting; break;
            case "sociability": cognitiveSociability = setting; break;
            case "eventFrequency": cognitiveEvents = setting; break;
        }
        intelligence?.Configure(key, setting);
    }

    /// <summary>
    /// Connects decision making to town services, creates the walking and parking links,
    /// and places residents and their vehicles. Entrances must be in place before parking is allocated.
    /// </summary>
    /// <param name="options">Town seed, resident distributions and initial decision controls.</param>
    internal void Initialize(TownSetupOptions options)
    {
        town.Visitors.Initialize(options.Seed);
        intelligence = new(options.Seed, town.Residents.Count, town.Cars.Count, expanded: true, profile: options.Profile)
        {
            FaultPriority = town.Events.Breakdowns.FaultPriority,
            QueueApproach = town.RoadTraffic.QueueApproach,
            BicycleUnhelpful = town.Bicycles.BicycleUnhelpful,
            InviteGathering = town.Events.Gatherings.Invite,
            Travel = new(town),
            NextObligation = town.Homes.NextObligation,
            Inspecting = id => town.Events.IsInspecting(id) || town.Recovery.IsRecoveryDuty(id) || town.Police.IsPoliceDuty(id)
        };
        Configure("sociability", options.Sociability);
        Configure("randomness", options.Randomness);
        Configure("baseRecall", options.BaseRecall);
        Configure("travelVariation", options.TravelVariation);
        observedPeople = new AgentSample[town.Residents.Count];
        observedVehicles = new VehicleSample[town.Cars.Count];
        // Curb exclusions must see every doorway before any bay is allocated.
        var station = new Point(-33, -27.95);
        var corner = town.Walks.Take(town.StreetCornerCount).MinBy(n => n.Position.Distance(station))!;
        town.AddWalkNode(new(town.Walks.Count, station, true) { Outward = new(0, 1) });
        town.ConnectWalks(corner.Id, town.Walks.Count - 1);
        town.Neighborhood.ConnectNeighborhoodEntrances();
        town.Interiors.IndexIndoorDoors(intelligence);
        town.ActivityLocations.ConnectActivityPaths();
        town.Homes.SetUpHomes(intelligence);
        town.Parking.BuildParkingAndLanes();
        town.SceneGeometry.IndexWalkingObstacles();
        town.Police.SetUpPolice();
        // InitialParkingTarget needs each owner's home before the first bay is chosen.
        foreach (var resident in intelligence.Residents)
            if (resident.VehicleId is { } vehicle) town.Cars[vehicle].OwnerId = resident.Id;
        foreach (var car in town.Cars)
        {
            if (car.Id >= town.Traffic) { car.Pending = true; car.Parking = true; continue; }
            var owner = town.Commutes.InitialParkingTarget(car);
            var bay = town.Parking.Bays.Where(b => town.Parking.CanUseBay(car, b) && b.CarId < 0 &&
                !town.Parking.BlockedByAnotherVehicle(car, b, placedCount: car.Id))
                .MinBy(b => b.Position.Distance(owner));
            if (bay is null) { car.Pending = true; continue; }
            SetParkedPose(car, bay);
        }
        var schoolCorners = town.Walks.Take(town.StreetCornerCount)
            .Where(w => w.Position.Distance(DailySchedule.SchoolGate) < 41).ToArray();
        foreach (var resident in intelligence.Residents)
        {
            var n = town.Residents[resident.Id];
            n.Name = resident.Name; n.Role = resident.Role;
            n.Female = resident.Id == 4 || resident.Id % 2 == 1;
            if (n.Id == FuelService.Mechanic) n.Node = town.Walks.Single(w => w.Entrance && w.Position == new Point(33, 33.4)).Id;
            // Keep young pedestrians within walking distance of school and the green.
            if (resident.Appearance!.Category == "child" && town.Walks[n.Node].Position.Distance(DailySchedule.SchoolGate) > 57)
                n.Node = schoolCorners[n.Id % schoolCorners.Length].Id;
            n.Position = town.Walks[n.Node].Position;
            if (town.Police.OnShift(n.Id)) town.Homes.ArriveDuringClockJump(n, town.Police.Door);
            if (resident.VehicleId is { } id)
            {
                var car = town.Cars[id];
                car.Cruise = DriverPace(car) * (2.8 + resident.Personality.RiskTolerance * 1.5 - resident.Personality.Conscientiousness * .2);
                car.Parking = true;
                car.Status = car.Kind == "bicycle" ? town.Bicycles.BikeStatus(car) : "Parked · waiting for its owner";
            }
        }
    }

    /// <summary>Combines a decision report with current household, duty, passenger, and road conditions.</summary>
    /// <param name="id">Resident or vehicle identifier, for example <c>person-4</c> or <c>car-1</c>.</param>
    /// <param name="detailed">Whether to append household details or road and parking telemetry.</param>
    /// <param name="graph">Whether to request graph data for a compact resident inspection.</param>
    /// <returns>The enriched report, or <see langword="null"/> if the entity or decision model is unavailable.</returns>
    internal InspectorReport? Inspect(string id, bool detailed = true, bool graph = false)
    {
        if (intelligence is null) return null;
        var parts = id.Split('-');
        if (parts.Length != 2 || !int.TryParse(parts[1], out var index) || index < 0) return null;
        return parts[0] switch
        {
            "person" when index < town.Residents.Count => InspectResident(index, detailed, graph),
            "car" when index < town.Cars.Count => InspectVehicle(index, detailed),
            _ => null
        };
    }

    /// <summary>Combines a resident's decisions with their current duties and home routine.</summary>
    private InspectorReport InspectResident(int index, bool detailed, bool graph)
    {
        var brain = town.Brain;
        var person = town.Residents[index];
        // A full report already contains the decision history used by the graph.
        var report = graph && !detailed ? brain.InspectGraph(index) : brain.Inspect(index, detailed);
        if (brain.Assigned(index)) report = town.Stories.PersonalStory(index, report);
        if (person.Role == "walker" || town.Homes.Households[index].Phase != HomePhase.Away)
            report = report with { HomeRoutine = town.Stories.HomeRoutine(index) };

        // Custody takes precedence over a duty or inspection still shown in the resident's plan.
        if (town.Events.IsInspecting(index))
            report = report with { Behavior = "Roadside inspection", StoryReason = person.State };
        if (brain.Custody.TryGetValue(index, out var release))
        {
            var minutes = (int)Math.Ceiling(Math.Max(0, release - town.Elapsed) * TownHoursPerSecond * 60);
            report = report with { Behavior = "In the holding cell", Destination = "Maplewood Police Station",
                StoryReason = $"Release in {minutes / 60}h {minutes % 60:00}m of town time." };
        }
        else if (person.Activity == "police")
            report = report with { Behavior = person.Role == "officer" ? "On police duty" : "Police incident",
                StoryReason = brain.GetCurrentIntent(index).Narrative };
        if (!detailed) return report;

        var identity = brain.Residents[index];
        var appearance = identity.Appearance!;
        var item = brain.GetCarriedItem(index);
        var room = town.Neighborhood.Apartment(index);
        var details = new InspectorSection("Life in the neighborhood", [
            new("Composed appearance", $"{appearance.Category}; height {appearance.Height:F2}, width {appearance.Width:F2}"),
            new("Head / body / legs / footwear", $"{appearance.Head} / {appearance.Body} / {appearance.Legs} / {appearance.Footwear}"),
            new("Carrying", item.Length == 0 ? "Empty hands" : item),
            new("Home address", identity.Home.Name),
            new("Room state", room.Sleeping ? "Home · asleep · lamp off" : room.Occupied ? "Home · awake · lamp on" : "Away · lamp off")
        ]);
        return report with { Sections = [.. report.Sections, details] };
    }

    /// <summary>Reports the owner or crew, adding live road and parking measurements only on request.</summary>
    private InspectorReport InspectVehicle(int index, bool detailed)
    {
        var car = town.Cars[index];
        InspectorReport report;
        // The police wagon reports its passengers instead of a private owner's plans.
        if (index == PoliceDispatch.Wagon)
        {
            var riders = car.Occupants.Select(id => new InspectorRow(
                town.Residents[id].Role == "officer" ? "Officer" : "Passenger", town.Residents[id].Name)).ToArray();
            report = new($"car-{index}", "Maplewood police wagon", "Maplewood Police Station", car.Status,
                car.Status, [new("On board", riders)], StoryReason: car.Status);
        }
        else report = town.Brain.InspectVehicle(index, detailed);

        if (town.Events.Breakdowns.FindInspection(car.OwnerId) is { } owner)
            report = report with { Behavior = owner.Car.Status, StoryReason = town.Residents[owner.Car.OwnerId].State };
        if (car.Kind == "bicycle") report = town.Bicycles.BikeReport(car, report);
        if (index == VehicleRecovery.Wrecker)
            report = report with { Behavior = car.Status, StoryReason = "On call for Miller’s Service Station." };
        else if (town.Recovery.Repairs.TryGetValue(index, out var repair))
            report = report with { Behavior = car.Status, StoryReason = town.Recovery.RepairTitle(repair) };
        if (!detailed) return report;

        var blocker = car.BlockedBy < 0 ? null : town.Visitors.RoadUser(car.BlockedBy);
        var upcoming = UpcomingStop(car);
        var admission = upcoming is null ? "No upcoming junction" :
            $"Exit room {town.HasExitRoom(car, upcoming)}; corridor conflict {town.Maneuvers.ManeuverBlocksJunction(car, upcoming)}; " +
            (town.Reservations.TryGetValue(upcoming.Node, out var slot)
                ? $"holder {slot.Car}, occupied {town.OccupiesIntersection(slot.Car, upcoming.Node)}, vehicle until {slot.VehiclesUntil:F1}, foot until {slot.PedestriansUntil:F1}"
                : "No reservation");
        var nextPose = car.Route.At(car.Distance + .05);
        var telemetry = new InspectorSection("Live road and parking telemetry", [
            new("Owner identity", car.Id == PoliceDispatch.Wagon ? "Maplewood Police Department" : $"Resident {car.OwnerId}: {town.Residents[car.OwnerId].Name}"),
            new("Occupants", string.Join(", ", car.Occupants.Select(id => town.Residents[id].Name))),
            new("Pose / speed", $"{car.Position.X:F2}, {car.Position.Z:F2} / {car.Velocity:F2} world units/s"),
            new("Destination", $"{car.TripX:F1}, {car.TripZ:F1}; road node {car.DestinationNode}"),
            new("Route remaining", $"{Math.Max(0, car.Route.Length - car.Distance):F1} world units"),
            new("Clearance blocker", blocker is null || blocker.Pending ? "None" : $"Vehicle {car.BlockedBy}: {blocker.Kind} at {blocker.Position.X:F2}, {blocker.Position.Z:F2}, yaw {blocker.Yaw:F2}; this yaw {car.Yaw:F2}"),
            new("Parking reservations", $"Current bay {car.CurrentBay}, destination bay {car.TargetBay}; awaiting space: {car.AwaitingBay}"),
            new("Junction wait", $"{car.StopTime:F1} seconds; held: {string.Join(", ", car.Passed)}"),
            new("Junction admission", admission),
            new("Physical pedestrian clearance", string.Join("; ", NearbyResidents(car.Position, 7).Where(n =>
                PointInsideVehicle(n.Position, nextPose.Position, nextPose.Yaw, car.Kind))
                .Select(n => $"{n.Id} at {n.Position.X:F3},{n.Position.Z:F3}; crossing {n.Crossing}; {n.State}; path {string.Join(",", n.Path)}; courtesy " +
                    (n.CourtesyPoint is { } refuge ? $"{refuge.X:F3},{refuge.Z:F3}" : "None")))),
            new("Exit lane neighbors", upcoming is null ? "" : string.Join("; ", NearbyCars(car.Route.At((upcoming.Distance + 9) % car.Route.Length).Position, 7)
                .Where(other => other != car).Select(other => $"{other.Id} at {other.Position.X:F2},{other.Position.Z:F2}, yaw {other.Yaw:F2}: {other.Status}; held {string.Join(",", other.Passed)}"))),
            new("Pedestrian hold", string.Join("; ", town.Residents.Take(town.Population).Where(n => n.Crossing &&
                car.Route.Stops.Any(s => s.Distance > car.Distance - 2 && s.Distance < car.Distance + 16 && n.Node / 4 == s.Node))
                .Select(n => $"{n.Id} at {n.Position.X:F2},{n.Position.Z:F2}: {n.State}, moving {n.Walking}; path {string.Join(",", n.Path)}; " +
                    $"blocked by {string.Join(",", town.Cars.Take(town.Traffic).Where(other => !other.Pending && n.Path.Count > 0 &&
                        InsideVehicle(n.Position + (town.Walks[n.Path[0]].Position - n.Position).Normalized * .05, other))
                        .Select(other => $"{other.Id} at {other.Position.X:F2},{other.Position.Z:F2}"))}"))),
            new("Parking corridor", $"Progress {car.Distance:F2}; claimed {car.ManeuverStart:F2}–{car.ManeuverUntil:F2}; departure ends {car.DepartureEnd:F2}; parking begins {car.ParkingStart:F2}"),
            new("Driver dynamics", "Intelligent Driver Model; personality acceleration/headway; oldest-feasible intersection admission")
        ]);
        return report with { Sections = [.. report.Sections, telemetry] };
    }

    internal string ExportMemory() => intelligence?.ExportMemory() ?? "";

    /// <summary>
    /// Resolves live incident locations and titles before appending scheduled and emergency bulletins.
    /// </summary>
    /// <returns>Current and resolved reports, or an empty array before the model is initialized.</returns>
    internal SocietyIncident[] GetIncidents() => intelligence?.Events.Select(e =>
    {
        var position = e.Kind == "breakdown" && e.TargetId is int id && town.Recovery.Repairs.ContainsKey(id)
            ? town.Cars[id].Position : new Point(e.X, e.Z);
        var title = e.Resolved ? e.Title : EventTitle(e);
        if (!e.Resolved && e.Kind is "fight" or "arrest")
        {
            var focus = town.Police.PoliceTarget(e);
            position = focus.Position;
            title = focus.Title;
        }
        return new SocietyIncident(e.Id, e.Kind, e.TargetId, e.Resolved, e.Resolution,
            e.Started, e.Expires, title, position.X, position.Z, e.KnownBy);
    }).Concat(town.Program.Bulletin).Concat(town.Events.Incidents.Bulletin).ToArray() ?? [];

    /// <summary>
    /// Restores a validated save, clears transient travel and incident state, and rebuilds routines
    /// at the saved hour while retaining the current weather and behavior controls.
    /// </summary>
    /// <param name="json">Memory JSON for the same town seed and capacities.</param>
    /// <exception cref="InvalidDataException">The saved data is invalid or incompatible with this town.</exception>
    internal void ImportMemory(string json)
    {
        if (intelligence is null) return;
        intelligence.ImportMemory(json);
        town.Events.Incidents.Reset();
        town.Visitors.ResetOutsideTraffic();
        town.Events.Gatherings.Reset();
        town.Recovery.RetireRecoveries(reset: true);
        intelligence.SetWeather(town.Weather);
        intelligence.RetireTraffic(town.RoadTraffic.TripInProgress, reset: true);
        town.Schedule.ResetDay();
        town.Homes.SetUpHomes(intelligence);
        town.RestoreElapsed(intelligence.Elapsed);
        motionRemainder = 0;
        town.Police.ResetPolice();
        // Rebuild temporary appointments at the saved hour. A seed switch can
        // still supply the user's current clock before the first snapshot.
        town.Homes.ResetClock();
        town.Configure("time", intelligence.Hour);
        intelligence.Configure("randomness", cognitiveRandomness);
        intelligence.Configure("baseRecall", baseRecall);
        intelligence.Configure("travelVariation", travelVariation);
        intelligence.Configure("sociability", cognitiveSociability);
        intelligence.Configure("eventFrequency", cognitiveEvents);
    }
    internal void SetFocus(double x, double z)
    {
        if (double.IsFinite(x) && double.IsFinite(z)) intelligence?.SetFocus(x, z);
    }

    /// <summary>
    /// Accumulates time for complete simulation steps, carrying any fraction
    /// into the next call. A pending crowd calculation must finish before
    /// another call can change the clock or the observations.
    /// </summary>
    /// <param name="realSeconds">Wall-clock seconds since the previous frame, clamped before applying town speed.</param>
    /// <returns>The initialized decision model for this frame.</returns>
    /// <exception cref="InvalidOperationException">The model is missing or a previous step is awaiting crowd counts.</exception>
    private IntelligenceWorld PrepareSocietyAdvance(double realSeconds)
    {
        if (awaitingCrowding) throw new InvalidOperationException("A crowding calculation is still in progress.");
        var brain = intelligence ?? throw new InvalidOperationException("The society has not been initialized.");
        motionRemainder += town.Paused ? 0 : Math.Clamp(realSeconds, 0, .35) * town.Speed;
        town.PrepareActiveAgents(town.Population);
        // Rebuild the edited hour before any decisions or movement. A paused
        // edit and the first running frame must start from the same scene.
        if (town.VenueVisits.ClosingSeek) RefreshSchedule(brain);
        else if (town.Homes.ManualTimeChange)
        {
            var dispatch = town.Homes.OpeningMorning || town.Visitors.ClockSeekPending;
            RefreshSchedule(brain);
            // A resident at the old hour may have blocked the only legal
            // bay for a newly re-enabled service vehicle. Retry after moves.
            if (town.Cars.Take(town.Traffic).Any(c => c.Pending)) PrepareSocietyPopulation();
            if (town.Visitors.ClockSeekPending) town.Visitors.RestoreThroughTraffic();
            if (dispatch) town.Scheduled.Deliveries.Update();
            RebuildSpatialIndex();
        }
        return brain;
    }

    /// <summary>Runs complete fixed steps using local crowd counts and carries unused time forward.</summary>
    /// <param name="realSeconds">Elapsed wall-clock seconds before clamping, pausing, and speed adjustment.</param>
    /// <returns>The resulting frame, even when no step was due.</returns>
    internal Snapshot Advance(double realSeconds)
    {
        var brain = PrepareSocietyAdvance(realSeconds);
        while (motionRemainder + 1e-9 >= FixedStep)
        {
            BeginSocietyStep();
            FinishSocietyStep(brain, null);
        }
        return SocietySnapshot(brain);
    }

    /// <summary>Advances autonomous steps using independently owned observations for each callback.</summary>
    /// <param name="realSeconds">Elapsed wall-clock seconds before clamping and scaling.</param>
    /// <param name="calculateCrowding">
    /// Receives a snapshot it may retain. Return one count per resident ID, or <see langword="null"/>
    /// to count locally for this step.
    /// </param>
    /// <returns>A task yielding the frame after all complete steps.</returns>
    internal Task<Snapshot> AdvanceParallel(double realSeconds, Func<AgentObservation[], Task<int[]?>> calculateCrowding) =>
        AdvanceWithHelpers(realSeconds, calculateCrowding, static society => society.CopyCallbackObservations());

    /// <summary>Copies this step’s observations, sharing unchanged immutable records across steps.</summary>
    /// <returns>An array the caller can retain or modify without changing the simulation buffers.</returns>
    private AgentObservation[] CopyCallbackObservations()
    {
        // External callers can retain or replace array entries. Share unchanged
        // immutable records, but give each invocation its own array of references.
        var cache = callbackObservations ??= new AgentObservation[observedPeople.Length];
        for (var i = 0; i < cache.Length; i++)
        {
            ref readonly var sample = ref observedPeople[i];
            if (cache[i] is not { } previous || AgentSample.From(previous) != sample)
                cache[i] = sample.ToObservation();
        }
        return (AgentObservation[])cache.Clone();
    }

    /// <summary>Advances the worker simulation using a reusable buffer for crowd calculations.</summary>
    /// <param name="realSeconds">Elapsed wall-clock seconds before clamping and scaling.</param>
    /// <param name="calculateCrowding">
    /// Borrows X, Z, and flag triples until its task completes. Return counts in resident ID order
    /// or <see langword="null"/> to use the local index.
    /// </param>
    /// <returns>A task yielding the snapshot after the last complete step.</returns>
    internal Task<Snapshot> AdvancePacked(double realSeconds, Func<double[], Task<int[]?>> calculateCrowding) =>
        AdvanceWithHelpers(realSeconds, calculateCrowding, static society => society.PackCrowding());

    /// <summary>Packs the current observations into the worker’s reusable input buffer.</summary>
    /// <returns>X, Z, and flag triples in resident ID order, valid until the next packing pass.</returns>
    private double[] PackCrowding()
    {
        var buffer = crowdingTriples ??= new double[observedPeople.Length * Crowding.Stride];
        Crowding.Pack(observedPeople, buffer);
        return buffer;
    }

    /// <summary>
    /// Captures each step before awaiting its crowd counts, then applies decisions and movement.
    /// While the callback is pending, another advance cannot overwrite the observations.
    /// </summary>
    /// <typeparam name="T">Element type of the callback’s observation or packed coordinate array.</typeparam>
    /// <param name="realSeconds">Elapsed wall-clock seconds before clamping and speed adjustment.</param>
    /// <param name="calculateCrowding">Computes counts from 0 through 9 for all residents or returns null to use local counts.</param>
    /// <param name="prepareInput">Builds the callback input from the observations captured for this step.</param>
    /// <returns>A task yielding the current snapshot after all whole steps have run.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="calculateCrowding"/> is null.</exception>
    /// <exception cref="ArgumentException">The crowd counts have an invalid length or value.</exception>
    /// <exception cref="InvalidOperationException">An autonomous town has no decision model or another crowd calculation is pending.</exception>
    private async Task<Snapshot> AdvanceWithHelpers<T>(double realSeconds, Func<T[], Task<int[]?>> calculateCrowding,
        Func<Society, T[]> prepareInput)
    {
        ArgumentNullException.ThrowIfNull(calculateCrowding);
        if (!town.Autonomous) return town.Advance(realSeconds);
        var brain = PrepareSocietyAdvance(realSeconds);
        while (motionRemainder + 1e-9 >= FixedStep)
        {
            BeginSocietyStep();
            int[]? counts;
            // A second advance would overwrite this step's observations while
            // the helper reads them. Keep the guard set across the await and
            // release it even if the helper throws or the request is canceled.
            awaitingCrowding = true;
            try { counts = await calculateCrowding(prepareInput(this)); }
            finally { awaitingCrowding = false; }
            // A null result uses this same step's local spatial index.
            FinishSocietyStep(brain, counts);
        }
        return SocietySnapshot(brain);
    }

    /// <summary>
    /// Advances the clock by one fixed step and captures resident and vehicle
    /// positions before residents move. Everyone decides from the same observations
    /// regardless of update order.
    /// </summary>
    private void BeginSocietyStep()
    {
        motionRemainder -= FixedStep;
        town.AdvanceFixedClock();
        town.Visitors.StepThroughTraffic();
        town.PrepareActiveAgents(town.Population);
        RebuildSpatialIndex();
        // Fill every slot, including inactive residents, so cognition sees changes
        // in density and can age needs without allocating a record for each actor.
        foreach (var n in town.Residents)
        {
            var active = n.Id < town.Population;
            var inside = n.VisitStage == "inside";
            observedPeople[n.Id] = new(n.Id, n.Position.X, n.Position.Z, active, n.Walking, inside, n.VehicleId, n.State);
        }
        foreach (var c in town.Cars)
        {
            var active = c.Id < town.Traffic && !c.Pending;
            var parked = c.Parking && c.Velocity < .1 && !c.AwaitingBay && c.Id != town.Fuel.VehicleId;
            observedVehicles[c.Id] = new(c.Id, c.OwnerId, c.Position.X, c.Position.Z, c.Velocity, active, parked, c.Broken, c.Status, c.Yaw);
        }
    }

    /// <summary>
    /// Applies decisions, scheduled duties, and incident overrides before moving
    /// residents. Rebuilds the spatial index so drivers check the pedestrians'
    /// updated positions.
    /// </summary>
    /// <param name="brain">Decision model that consumes the observations captured at the start of the step.</param>
    /// <param name="crowdCounts">Counts indexed by resident ID, or <see langword="null"/> to compute them from the same observations.</param>
    private void FinishSocietyStep(IntelligenceWorld brain, int[]? crowdCounts)
    {
        town.Fuel.Update(brain);
        brain.StepSamples(FixedStep, town.Elapsed, town.Hour, town.Weather, town.Population, observedPeople, observedVehicles, crowdCounts);
        town.Recovery.UpdateWorkshop(brain);
        var skipShift = town.Homes.ManualTimeChange && town.Homes.PreviousClock != town.ClockHour;
        town.Schedule.Update(brain);
        town.Scheduled.Deliveries.Update();
        town.Police.Update(brain, skipShift);
        town.Events.Gatherings.Update();
        town.Events.Incidents.Update();
        foreach (var n in town.Residents.Take(town.Population)) MoveResident(n, FixedStep);
        town.Pepper.Step();
        RebuildSpatialIndex();
        town.Events.Breakdowns.Update();
        foreach (var c in town.Cars.Take(town.Traffic).Where(c => !c.Pending))
            if (!town.Recovery.MoveRecovery(c)) MoveOwnedVehicle(c, FixedStep);
        town.Visitors.Step(FixedStep);
    }

    /// <summary>
    /// Rebuilds assignments and visible activity descriptions after a clock or schedule change
    /// without advancing motion or conversation timers.
    /// </summary>
    /// <param name="brain">Decision model to synchronize with the town clock and updated duties.</param>
    private void RefreshSchedule(IntelligenceWorld brain)
    {
        // Reconstruct the scene without spending any motion or bubble time.
        brain.SetClockWhilePaused(town.ClockHour, town.Weather);
        var skipShift = town.Homes.ManualTimeChange && town.Homes.PreviousClock != town.ClockHour;
        town.Schedule.Update(brain);
        town.Police.Update(brain, skipShift, refreshOnly: true);
        town.Events.Gatherings.Update(refreshOnly: true);
        if (skipShift)
            foreach (var car in town.Cars.Take(town.Traffic))
                if (car.Kind == "sedan" && car.Parking && !car.Pending && !car.Trip && !car.Broken && car.Occupants.Count == 0)
                    car.Status = ParkedStatus(car);
        foreach (var n in town.Residents.Take(town.Population))
        {
            var intent = brain.GetCurrentIntent(n.Id);
            if (!brain.Assigned(n.Id) && n.Activity == intent.Activity) continue;
            n.Activity = intent.Activity;
            n.State = intent.Narrative;
        }
    }

    /// <summary>
    /// Applies outstanding scene changes and copies mutable poses and passenger lists for the renderer.
    /// </summary>
    /// <param name="brain">Source of resident appearance, carried items, and traffic wait information.</param>
    /// <returns>A snapshot that can be retained while the simulation advances.</returns>
    private Snapshot SocietySnapshot(IntelligenceWorld brain)
    {
        if (town.Homes.ManualTimeChange || town.Paused && (town.Schedule.PreviousPopulation.HasValue || town.Schedule.LastWet != town.Schedule.Wet))
            RefreshSchedule(brain);
        else if (town.Paused && town.Schedule.RefreshPending && town.Program.Bulletin.Count > 0)
            town.Program.Update(town.ClockHour, town.Schedule.Wet, refreshOnly: true);
        // The renderer and worker delta encoder can both hold the previous frame.
        // Copy moving poses and occupants here. Only stable identity data is shared.
        return new(town.Hour, town.Elapsed, town.Weather, town.Paused, town.Speed,
            town.Cars.Select(c => new CarPose(c.Id, c.Kind, c.Position.X, c.Position.Z, c.Yaw, c.Reversing ? -c.Velocity : c.Velocity, c.Status,
                c.Id < town.Traffic && !c.Pending, c.Turn, c.OwnerId, c.Occupants.ToArray(), c.Broken, c.Revision,
                town.Events.Breakdowns.FindInspection(c.OwnerId)?.Hood ?? 0,
                c.Trip && !c.Broken && !c.Pending && c.Occupants.Count > 0 && !town.Fuel.AtPump(c), c.Id == PoliceDispatch.Wagon && town.Police.PoliceResponding,
                c.Id == PoliceDispatch.Wagon && town.Police.Run is { Stage: PoliceStage.Boarding, People.Length: > 0 },
                brain.HasLongTrafficWait(c.Id) && town.RoadTraffic.BlockedInTraffic(c))).ToArray(),
            town.Residents.Select(n => new ResidentPose(n.Id, n.Name, n.Role, n.Female, n.Position.X, n.Position.Z, n.Yaw,
                n.State, n.Phase, n.Id < town.Population, n.Walking, n.VisitStage == "inside" || n.VehicleId.HasValue,
                n.ActionProgress, n.VehicleId, n.Activity, "", n.Revision,
                brain.Residents[n.Id].Appearance,
                n.Activity is "pupil" or "leaving" or "home" ? "schoolbook" : brain.GetCarriedItem(n.Id), town.GetActivity(n.Id))).ToArray(),
            town.WorkerDebug.GetView(), TrainState(), town.Layout, town.Neighborhood.Apartments(), town.GetPlaceHours(),
            town.Layout.SignalSites.Select(s => TownLayout.SignalPhaseAt(s.Node, town.Elapsed)).ToArray(), town.Fuel.FuelServiceSnapshot(), town.Moments.Capture(), Strays.NightRounds(town.ClockHour, town.Elapsed, town.Schedule.Wet), town.Recovery.WorkshopSnapshot(),
            town.NightWalks.GroundMarks(), town.Pepper.PepperPose(), town.Visitors.VisitorSnapshot(), town.Events.Incidents.Fire.Snapshot());
    }

    /// <summary>
    /// Adjusts walking pace, moves the resident, and advances the walking animation
    /// by the distance actually covered.
    /// </summary>
    /// <param name="n">Resident whose movement and animation phase are updated.</param>
    /// <param name="dt">Duration of this movement step in simulation seconds.</param>
    internal void MoveResident(Resident n, double dt)
    {
        var start = n.Position;
        var child = intelligence!.Residents[n.Id].Appearance!.Category == "child";
        n.BeginMovement(town.Elapsed, child);
        StepResident(n, dt);
        // The renderer uses this phase for both feet and arms. Follow the actual
        // distance, including short steps in a group or at the end of a path.
        n.Phase += n.Walking ? start.Distance(n.Position) / .875 : dt;
    }

    /// <summary>
    /// Gives collision recovery and evacuation first control of movement.
    /// During ordinary travel, a resident already crossing the road follows
    /// the crossing path before acting on a new destination.
    /// </summary>
    /// <param name="n">Resident whose intent, current trip, or emergency response determines the next movement.</param>
    /// <param name="dt">Simulation seconds available for walking, boarding, or crossing a doorway.</param>
    private void StepResident(Resident n, double dt)
    {
        var intent = intelligence!.GetCurrentIntent(n.Id);
        n.Activity = intent.Activity;
        n.Walking = false;
        if (town.Events.Incidents.Collision is { } hit && hit.Person == n) { town.Events.Incidents.MoveImpact(hit); return; }
        if (town.Events.Incidents.Fire.MoveEvacuee(n)) return;
        if (n.Id == town.Cars[VehicleRecovery.Wrecker].OwnerId && town.Recovery.WreckerAvailable)
        {
            n.State = town.Cars[VehicleRecovery.Wrecker].Status;
            return;
        }
        if (town.Events.Breakdowns.TryMoveInspector(n, dt)) return;
        // Stand up into the same aisle even when rain or a new duty cancels a reservation.
        if (n.Seat is { } seat && (intelligence.ReservedSlot(n.Id) != seat ||
            intent.DestinationX != seat.X || intent.DestinationZ != seat.Z || n.Path.Count > 0))
        {
            var aisle = new Point(seat.ApproachX, seat.ApproachZ);
            var back = aisle - n.Position;
            if (back.Length is > .01 and < 1.5 && n.VisitStage.Length == 0 && !n.VehicleId.HasValue)
            {
                var step = n.Position + back.Normalized * Math.Min(back.Length, dt * n.WalkingPace);
                if (!town.SceneGeometry.WalkingPathClear(n.Position, step, seat) || VehicleBlocksStep(n.Position, step)) return;
                n.Walking = true;
                n.Position = step;
                n.Yaw = Math.Atan2(back.X, back.Z);
                n.State = "Leaving the seat";
                n.GoalNode = -1;
                return;
            }
            n.Seat = null;
        }
        if (n.Crossing && n.Path.Count > 0) { town.FollowWalkingPath(n, dt, true); return; }
        if (n.VehicleId == PoliceDispatch.Wagon)
        {
            n.Position = town.Cars[PoliceDispatch.Wagon].Position;
            n.Yaw = town.Cars[PoliceDispatch.Wagon].Yaw;
            n.State = intent.Narrative;
            return;
        }
        if (n.VisitStage == "inside" && town.VenueVisits.MoveInsideVenue(n, dt)) return;
        if (intent.Activity == "nightwalk" && n.VisitStage.Length == 0 && town.NightWalks.StepNightWalk(n, ref dt)) return;
        dt = town.Scheduled.School.GroupStep(n, dt);
        // Once the car has parked, the attendant can leave the refuge used during its approach.
        if (n.Id == FuelService.Mechanic && town.Fuel.VehicleId >= 0 && town.Fuel.AtPump(town.Cars[town.Fuel.VehicleId])) n.CourtesyPoint = null;
        else if (!n.VehicleId.HasValue && n.VisitStage.Length == 0 && town.Courtesy.GiveDriverRoom(n, dt)) return;
        if (!n.VehicleId.HasValue && n.VisitStage.Length == 0 && town.Pepper.HoldForPepper(n)) return;
        if (intent.Activity == "gathering") { town.Events.Gatherings.Step(n, intent, dt); return; }
        if (intent.Activity == "police" && n.VisitStage.Length == 0 && town.Police.StepPolice(n, intent, dt)) return;
        if (n.Path.Count > 0 && n.Position.Distance(town.Walks[n.Node].Position) > .12)
        { town.FollowWalkingPath(n, dt, true); return; }
        if (town.Fuel.AttendFuelPump(n, dt)) return;
        if (town.Recovery.CollectMotor(n, dt)) return;
        if (n.VehicleId is { } riding)
        {
            var vehicle = town.Cars[riding];
            n.Position = vehicle.Position; n.Yaw = vehicle.Yaw;
            if (town.Fuel.AtPump(vehicle))
            {
                n.State = town.Fuel.FillingSince < 0 ? "Waiting at Miller’s" : "Getting gasoline at Miller’s";
                return;
            }
            n.State = vehicle.Trip ? "Driving to a destination" : "Parking and stepping out";
            if (vehicle.Kind == "bicycle") n.State = vehicle.Trip ? "Cycling to the bicycle rack" : "Locking the bicycle";
            if (!vehicle.Trip && !vehicle.AwaitingBay && vehicle.Velocity < .1 && town.Elapsed > vehicle.StayUntil)
            {
                var exit = VehicleDoorStand(vehicle);
                if (!town.SceneGeometry.WalkingPositionClear(exit) || VehicleBlocksStep(exit, exit, vehicle)) return;
                vehicle.Occupants.Remove(n.Id); n.VehicleId = null; n.Position = exit;
                n.Node = town.WalkDetours.NearestWalkNode(exit);
                n.GoalNode = -1; n.Path = ArraySegment<int>.Empty; n.State = "Leaving the vehicle";
                if (vehicle.Kind == "bicycle") n.State = "Walking from the bicycle rack";
                town.Commutes.LeaveCommuteVehicle(n, vehicle, intent);
            }
            return;
        }
        var destination = new Point(intent.DestinationX, intent.DestinationZ);
        if (intent.Activity == "deliver" && intent.MailboxIndex is { } mailbox && mailbox >= 0 && mailbox < town.MailboxNodes.Count)
            destination = town.Walks[town.MailboxNodes[mailbox]].Position;
        var boarding = intent.WantsVehicle && intent.VehicleId is { } id && id != PoliceDispatch.Wagon && id < town.Traffic && !town.Cars[id].Pending;
        Car? car = boarding ? town.Cars[intent.VehicleId!.Value] : null;
        if (car is not null)
        {
            if (car.Trip || car.Broken) { n.State = "Waiting for the vehicle"; return; }
            destination = VehicleDoorStand(car);
            if (n.Position.Distance(destination) < (car.Kind == "bicycle" ? .35 : 1.1) && n.Path.Count == 0 &&
                town.SceneGeometry.WalkingPathClear(n.Position, destination))
            {
                n.State = car.Kind == "bicycle" ? "Unlocking the bicycle" : "Entering the vehicle";
                if (car.Kind == "bicycle") n.Yaw = Math.Atan2(car.Position.X - n.Position.X, car.Position.Z - n.Position.Z);
                car.Boarding += dt;
                if (car.Boarding >= 1.2)
                {
                    car.Boarding = 0; car.Occupants.Add(n.Id); n.VehicleId = car.Id;
                    town.Fuel.StartJourney(car, new Point(intent.DestinationX, intent.DestinationZ));
                    n.Position = car.Position; n.Path = ArraySegment<int>.Empty; n.GoalNode = -1;
                }
                return;
            }
        }
        if (n.VisitStage.Length > 0)
        {
            var door = town.Walks[n.Node];
            n.Wait = Math.Max(0, n.Wait - dt);
            n.ActionProgress = 1 - n.Wait / 1.2;
            if (n.VisitStage == "retreating")
            {
                var interior = door.Position - door.Outward * 1.15; var back = interior - n.Position;
                n.State = "Stepping back inside for passing traffic"; n.Walking = true;
                n.Position += back.Normalized * Math.Min(back.Length, n.Pace * dt);
                if (n.Position.Distance(interior) < .02) { n.Position = interior; n.VisitStage = "inside"; n.Wait = 1; }
            }
            else if (n.VisitStage == "entering")
            {
                n.State = town.Homes.DoorAction(n, n.Node, true); n.Walking = true;
                n.Yaw = Math.Atan2(-door.Outward.X, -door.Outward.Z);
                var entering = door.Position - door.Outward * (n.ActionProgress * 1.15);
                if (VehicleBlocksStep(n.Position, entering))
                { n.Wait += dt; n.Walking = false; n.State = "Waiting for a vehicle to clear the doorway"; return; }
                n.Position = entering;
                if (n.Wait == 0) { n.Aisle = 0; n.VisitStage = "inside"; }
            }
            else if (n.VisitStage == "inside")
            {
                n.State = town.Homes.InsideStory(n, intent);
                var leaving = n.Wait == 0 && (!intent.Inside || n.Position.Distance(destination) > 3);
                if (!town.Interiors.WalkInterior(n, intent, leaving, dt) && leaving)
                {
                    if (n.Activity == "recess" && !town.Scheduled.Recess.DoorClear(n, door.Position)) return;
                    n.VisitStage = "exiting"; n.Wait = 1.2;
                }
            }
            else
            {
                n.State = town.Homes.DoorAction(n, n.Node, false); n.Walking = true;
                n.Yaw = Math.Atan2(door.Outward.X, door.Outward.Z);
                var exiting = door.Position - door.Outward * ((1 - n.ActionProgress) * 1.15);
                if (VehicleBlocksStep(n.Position, exiting))
                { n.VisitStage = "retreating"; n.Walking = false; n.State = "Waiting for a vehicle to clear the doorway"; return; }
                n.Position = exiting;
                if (n.Wait == 0) { n.VisitStage = ""; n.Position = door.Position; n.GoalNode = -1; }
            }
            return;
        }
        if (!intent.Travelling && n.Position.Distance(destination) < 2)
        {
            // A conversation can interrupt a walk at a corner. The next leg
            // back to the same goal must still use the remaining crosswalks.
            if (n.Path.Count > 0)
            {
                n.Path = ArraySegment<int>.Empty;
                n.Detour.Clear();
                n.DetourGoal = null;
                n.GoalNode = -1;
            }
            n.Crossing = false;
            if (intent.Inside)
            {
                // The last waypoint can be a pavement node even when it is just
                // inches from the door, as at the Bijou. Find the actual entrance.
                if (!town.Walks[n.Node].Entrance || town.Walks[n.Node].Position.Distance(destination) > .4)
                    n.Node = town.WalkDetours.NearestWalkNode(destination);
                if (town.Walks[n.Node].Entrance && n.Position.Distance(town.Walks[n.Node].Position) < 2)
                {
                    n.VisitStage = "entering";
                    n.Wait = 1.2;
                    n.State = town.Homes.DoorAction(n, n.Node, true);
                    return;
                }
            }
            n.State = intent.Gesture.Length > 0 ? intent.Gesture : intent.Narrative;
            if (intelligence.ActiveSlot(n.Id) is { } active)
            {
                n.Position = destination;
                n.Yaw = active.Yaw;
                if (intent.Gesture == "hopscotch")
                {
                    var beat = intent.ActionProgress * 36 - (active.Id == "hopscotch-1" ? 18 : 0);
                    if (beat > 7.5 && beat < 16) n.Yaw = Math.PI * Math.Min(1, Math.Min(beat - 7.5, 16 - beat) * 2);
                }
            }
            else if (town.Schedule.Duties.TryGetValue(n.Id, out var appointment))
            {
                n.Yaw = appointment.Yaw;
                n.State = intent.Narrative;
            }
            else if (intent.PartnerId is { } partner)
            {
                var direction = town.Residents[partner].Position - n.Position;
                n.Yaw = Math.Atan2(direction.X, direction.Z);
            }
            n.ActionProgress = intent.ActionProgress;
            if (intent.Gesture == "delivering")
            {
                n.State = "Delivering a letter";
                if (intent.MailboxIndex is { } stop) n.Yaw = town.MailboxYaw(stop);
            }
            return;
        }
        if (intent.Activity is "usher" or "moviegoer" && intent.Travelling && town.Scheduled.Bijou.StepInLine(n, destination, dt))
            return;
        // Walking nodes are fixed after initialization; reuse only an exact destination match.
        var slot = boarding ? null : intelligence.ReservedSlot(n.Id);
        if (n.CachedGoalDestination != destination)
        {
            n.CachedGoalNode = slot is null ? town.WalkDetours.NearestWalkNode(destination) : town.ActivityLocations.Approaches[slot.Id];
            n.CachedGoalDestination = destination;
        }
        var goal = n.CachedGoalNode;
        // Finish a committed crossing before allowing cognition to change the physical route.
        if (goal != n.GoalNode && !n.Crossing && n.Seat == null)
        {
            n.GoalNode = goal;
            if (n.Path.Count == 0) n.Node = town.WalkDetours.NearestWalkNode(n.Position);
            // Start at the first node unless already there or dismounting
            // partway along the same sidewalk.
            var path = new ArraySegment<int>(town.FindWalkPath(n.Node, goal));
            n.Path = n.Position.Distance(town.Walks[n.Node].Position) <= .12 ||
                town.Bicycles.OnFirstSidewalk(n.Position, path.AsSpan()) ? path.Slice(1) : path;
        }
        if (n.Path.Count > 0) { town.FollowWalkingPath(n, dt, true); return; }
        if (n.Detour.Count > 0 && town.WalkDetours.WalkDetour(n, destination, dt)) return;
        if (town.NightWalks.SkirtSleeper(n, destination, dt)) return;
        var delta = destination - n.Position;
        var next = n.Position + delta.Normalized * Math.Min(delta.Length, n.WalkingPace * dt);
        var tolerance = slot is not null || n.Id == FuelService.Mechanic ||
            intent.Activity is "nightpost" or "daypost" or "usher" or "moviegoer" or "opening" or "closing" or "leaving" or "recess" or "band" or "audience" or "garden" ? .01 : .25;
        if (delta.Length > tolerance && town.SceneGeometry.WalkingPathClear(n.Position, next, slot) &&
            !VehicleBlocksStep(n.Position, next))
        {
            if (slot?.SeatId != null) n.Seat = slot;
            n.Walking = true; n.State = car is null ? "walking" : car.Kind == "bicycle" ? "Walking to the bicycle rack" : "Walking to the vehicle";
            n.Yaw = Math.Atan2(delta.X, delta.Z); n.Position = next;
        }
        else if (delta.Length <= tolerance || !town.WalkDetours.WalkDetour(n, destination, dt)) n.State = intent.Gesture.Length > 0 ? intent.Gesture : intent.Narrative;
    }

    /// <summary>
    /// Coordinates departure, travel, and parking for a resident's vehicle.
    /// The vehicle keeps its original bay reserved until it clears the departure
    /// maneuver so another vehicle cannot park there too early.
    /// </summary>
    /// <param name="car">Resident or service vehicle whose parking, trip, and occupant positions are updated.</param>
    /// <param name="dt">Simulation seconds available for this vehicle’s movement.</param>
    private void MoveOwnedVehicle(Car car, double dt)
    {
        if (town.Events.Breakdowns.HandleVehicle(car, dt)) return;
        if (town.Fuel.AtPump(car))
        {
            car.Status = town.Fuel.FillingSince < 0 ? "Waiting for the attendant" : "Refueling at Miller’s";
            return;
        }
        if (car.AwaitingBay && car.Occupants.Count > 0)
        {
            if (town.Elapsed - car.AwaitingSince > 15)
            {
                car.AwaitingBay = false; car.Parking = true; car.StayUntil = town.Elapsed + 1.2;
                car.Status = "No parking available · continuing on foot"; return;
            }
            if (town.Elapsed > car.RetryAt) { car.RetryAt = town.Elapsed + 1; PlanTrip(car, new(car.TripX, car.TripZ)); }
            if (car.AwaitingBay) { car.Status = "Waiting for an available destination bay"; return; }
        }
        if (car.Occupants.Count == 0 || !car.Trip)
        {
            car.Velocity = 0; car.Parking = true;
            if (car.Kind == "bicycle" && (car.OwnerId >= town.Population || town.Residents[car.OwnerId].State != "Unlocking the bicycle"))
                car.Boarding = 0;
            car.Status = ParkedStatus(car);
            return;
        }

        car.Parking = false;
        if (!town.Maneuvers.AdmitManeuver(car)) { town.Parking.WaitForManeuver(car); return; }
        // A departure can reserve a junction before reaching its nine-unit radius.
        // Keep that admission until the car has crossed and left its approach.
        town.ReleaseClearedJunctions(car);
        if (town.Events.Breakdowns.HasBreakdowns || car.StopTime >= 30) town.Parking.TryAlternateParking(car);
        town.MoveCar(car, dt, town.Population);
        if (car.Kind == "bicycle" && car.Status == "Cruising through Maplewood") car.Status = "Cycling through Maplewood";
        // Finish a centimeter-close curb arrival at its last collision-safe pose.
        if (car.TargetBay >= 0 && car.Distance >= car.ParkingStart &&
            car.Route.Length - car.Distance < .05 && car.Position.Distance(town.Parking.Bays[car.TargetBay].Position) < .05)
        { car.Trip = false; car.Velocity = 0; }
        if (car.CurrentBay >= 0 && car.Distance >= car.DepartureEnd)
        { town.Parking.Bays[car.CurrentBay].CarId = -1; car.CurrentBay = -1; }
        if (!car.Trip)
        {
            car.CurrentBay = car.TargetBay; car.TargetBay = -1;
            car.Passed.Clear(); car.ManeuverUntil = 0;
            car.Parking = true; car.StayUntil = town.Elapsed + 1.2;
            car.Status = car.Kind == "bicycle" ? town.Bicycles.BikeStatus(car) : "Parking at the destination";
        }
        foreach (var occupant in car.Occupants) town.Residents[occupant].Position = car.Position;
    }

    private string ParkedStatus(Car car)
    {
        if (car.Kind == "bicycle") return town.Bicycles.BikeStatus(car);
        if (car.Id == PoliceDispatch.Wagon) return town.Police.WagonStatus;
        var home = town.Homes.Households[car.OwnerId];
        if (home.Commute is { Phase: CommutePhase.Outbound or CommutePhase.Working } trip && trip.WorkBay == car.CurrentBay)
            return "Parked · owner at work";
        return home.AtDoor ? "Parked · owner at home" : "Parked · owner on an errand";
    }

    /// <summary>
    /// Ends trips affected by a population or traffic reduction, returns occupants to clear sidewalk corners,
    /// and releases parking bays, junction reservations, and affected service calls.
    /// </summary>
    internal void RetireInactivePairs()
    {
        town.Events.Breakdowns.RetireInspections();
        town.Recovery.RetireRecoveries(reset: false);
        if (town.Fuel.VehicleId >= 0 && (town.Fuel.VehicleId >= town.Traffic || town.Cars[town.Fuel.VehicleId].OwnerId >= town.Population))
            town.Fuel.EndService(intelligence!);
        foreach (var car in town.Cars.Where(c => c.Id >= town.Traffic || c.Occupants.Any(id => id >= town.Population)))
        {
            foreach (var id in car.Occupants)
            {
                var n = town.Residents[id];
                var corner = town.Walks.Take(town.StreetCornerCount).OrderBy(w => w.Position.Distance(car.Position))
                    .First(w => town.Visitors.ActiveRoadUsers().All(c => c == car || !InsideVehicle(w.Position, c)));
                n.VehicleId = null; n.Position = corner.Position; n.Node = corner.Id;
                n.Path = ArraySegment<int>.Empty; n.GoalNode = -1; n.Crossing = n.Walking = false;
                n.State = "Trip interrupted · safely on the sidewalk"; n.Revision++;
            }
            car.Occupants.Clear(); car.Trip = false; car.Velocity = 0; car.Pending = true; car.Revision++;
            car.Broken = false;
            car.AwaitingBay = false;
            foreach (var bay in town.Parking.Bays.Where(b => b.CarId == car.Id)) bay.CarId = -1;
            car.CurrentBay = car.TargetBay = -1;
            foreach (var node in town.Reservations.Where(p => p.Value.Car == car.Id).Select(p => p.Key).ToArray()) town.ReleaseIntersection(node);
        }
        town.Police.RetirePoliceCall();
        town.Events.Gatherings.Update(refreshOnly: true);
        intelligence!.RetireTraffic(id => town.Recovery.Repairs.ContainsKey(id) || town.RoadTraffic.TripInProgress(id), reset: false);
    }

    /// <summary>
    /// Tests a parking bay against eligibility, occupancy, other vehicles, and nearby pedestrians.
    /// </summary>
    /// <param name="car">Vehicle to place, excluded from footprint checks.</param>
    /// <param name="bay">Candidate space with its parked position and heading.</param>
    /// <returns>True if the vehicle can be placed there without displacing another road user.</returns>
    internal bool SafeParkingSpace(Car car, ParkingBay bay) =>
        bay.CarId < 0 && town.Parking.CanUseBay(car, bay) &&
        town.Visitors.ActiveRoadUsers().Where(c => c != car).All(c =>
            !VehicleFootprintsOverlap(bay.Position, bay.Yaw, c.Position, c.Yaw, car.Kind, c.Kind)) &&
        town.Residents.Take(town.Population).Where(n => !n.VehicleId.HasValue).All(n =>
            car.Id == VehicleRecovery.Wrecker && n.Id == car.OwnerId && n.Position == VehicleRecovery.TowStand || n.Position.Distance(bay.Position) > 3);

    /// <summary>Sets the same bay, pose and stationary route on initial placement and later transfers.</summary>
    private static void SetParkedPose(Car car, ParkingBay bay)
    {
        bay.CarId = car.Id; car.CurrentBay = bay.Id;
        car.Position = bay.Position; car.Yaw = bay.Yaw; car.Distance = 0;
        car.Passed.Clear(); car.Pending = false; car.Parking = true;
        car.Route = new Route(); car.Route.Add(bay.Position); car.Route.Add(bay.Position + bay.Direction);
    }

    /// <summary>Transfers a vehicle to a chosen bay and resets its trip, route, and boarding state.</summary>
    /// <param name="car">Vehicle to remove from any previous bay and mark as parked.</param>
    /// <param name="bay">Available space whose position, heading, and lane direction define the new pose.</param>
    internal void PlaceParkedVehicle(Car car, ParkingBay bay)
    {
        if (car.CurrentBay >= 0) town.Parking.Bays[car.CurrentBay].CarId = -1;
        SetParkedPose(car, bay);
        car.TargetBay = -1;
        car.Velocity = car.StopTime = car.ParkOffset = car.Boarding = 0;
        car.Trip = car.AwaitingBay = false;
        car.Revision++;
        if (car.Kind == "bicycle") car.Status = town.Bicycles.BikeStatus(car);
    }

    /// <summary>
    /// Retries parking for pending vehicles, moves returning pedestrians clear of traffic,
    /// and records the active counts for the next population change.
    /// </summary>
    internal void PrepareSocietyPopulation()
    {
        foreach (var car in town.Cars.Take(town.Traffic).Where(c => c.Pending))
        {
            var target = town.Commutes.InitialParkingTarget(car);
            var bay = town.Parking.Bays.Where(b => SafeParkingSpace(car, b)).MinBy(b => b.Position.Distance(target));
            if (bay is not null) PlaceParkedVehicle(car, bay);
        }
        foreach (var n in town.Residents.Skip(town.LastPopulation).Take(Math.Max(0, town.Population - town.LastPopulation)).Where(n => n.Crossing))
        {
            if (!town.Visitors.ActiveRoadUsers().Any(c => InsideVehicle(n.Position, c))) continue;
            var corner = town.Walks.Skip(n.Node / 4 * 4).Take(4).First(w => town.Visitors.ActiveRoadUsers().All(c => !InsideVehicle(w.Position, c)));
            n.Node = corner.Id; n.Position = corner.Position; n.Crossing = n.Walking = false;
            n.Path = ArraySegment<int>.Empty; n.GoalNode = -1; n.Revision++;
        }
        town.Recovery.PrepareWrecker();
        town.RememberActiveCounts();
    }

    /// <summary>
    /// Selects parking and a legal lane path for the trip. Drivers can wait for a bay,
    /// while a cyclist without a destination rack leaves the bicycle behind.
    /// </summary>
    /// <param name="car">Vehicle starting from its current parking bay.</param>
    /// <param name="destination">World position of the errand or appointment, used to rank available spaces.</param>
    /// <param name="preferredBay">Preselected destination bay, or <see langword="null"/> to search near the destination.</param>
    internal void PlanTrip(Car car, Point destination, ParkingBay? preferredBay = null)
    {
        car.TripX = destination.X; car.TripZ = destination.Z;
        var bay = preferredBay ?? (car.Kind == "bicycle" ? town.Bicycles.NearestBikeSpace(car, destination) :
            town.Parking.Bays.Where(b => town.Parking.CanUseBay(car, b) && b.CarId < 0 &&
                !town.Parking.BlockedByAnotherVehicle(car, b))
                .MinBy(b => b.Position.Distance(destination)));
        // Another rider can claim the last nearby slot between deciding and
        // boarding. Leave the bicycle at its original rail and walk this errand.
        if (car.Kind == "bicycle" && bay is null)
        {
            car.AwaitingBay = car.Trip = false;
            car.Parking = true;
            car.StayUntil = town.Elapsed;
            return;
        }
        if (bay is null || car.CurrentBay < 0) { if (!car.AwaitingBay) car.AwaitingSince = town.Elapsed; car.AwaitingBay = true; car.Trip = false; return; }
        var source = town.Parking.Bays[car.CurrentBay];
        var start = source.LaneId;
        var lanePath = town.Parking.FindLanePath(start, bay.LaneId);
        // A pullout near a junction can commit the first turn before the
        // driver reaches a stop line. Avoid routing straight into a breakdown.
        if (lanePath.Count > 2 && town.Recovery.BlocksLane(lanePath[1]) &&
            town.Recovery.ServicePath(town.Parking.Lanes[start], town.Parking.Lanes[bay.LaneId]) is { Length: > 1 } clearPath)
            lanePath = clearPath;
        // A same-lane bay behind the car requires a legal circuit, not a reverse teleport.
        if (lanePath.Count < 2) { car.AwaitingBay = true; car.Trip = false; return; }
        FollowLanes(car, lanePath, bay, source);
    }

    /// <summary>
    /// Reserves the destination bay when provided and builds the vehicle’s departure, turns,
    /// and arrival along a directed lane path.
    /// </summary>
    /// <param name="car">Vehicle whose current position starts the new route.</param>
    /// <param name="lanePath">At least two ordered lane IDs, including the starting and destination lanes.</param>
    /// <param name="bay">Space to claim at the destination. A null bay requires a custom arrival.</param>
    /// <param name="source">Departure bay, or null to continue from the current position and keep the queue wait.</param>
    /// <param name="specialArrival">Optional callback that appends the final approach using the route and outgoing direction.</param>
    /// <param name="fromGarage">Whether to append a garage exit before joining the street.</param>
    internal void FollowLanes(Car car, IReadOnlyList<int> lanePath, ParkingBay? bay, ParkingBay? source,
        Action<Route, Point>? specialArrival = null, bool fromGarage = false)
    {
        var heading = Point.FromYaw(car.Yaw);
        if (bay is not null) bay.CarId = car.Id;
        car.TargetBay = bay?.Id ?? -1; car.AwaitingBay = false;
        car.AwaitingSince = -1;
        var ids = lanePath.Skip(1).Select(id => town.Parking.Lanes[id].From).Append(town.Parking.Lanes[lanePath[^1]].To).ToList();
        var route = new Route(); route.Add(car.Position);
        var startDirection = town.Parking.Lanes[lanePath[0]].Direction;
        if (source is not null) ParkingManager.AddParkingCurve(route, car.Position, source.Exit, startDirection, false, source.IsBicycle);
        if (fromGarage) VehicleRecovery.AddGarageExit(route, car.Position);
        car.DepartureEnd = route.Length;
        car.ParkingStart = double.MaxValue; car.ManeuverUntil = 0; car.ManeuverRetry = 0;
        var prior = car.Position - heading * 12;
        for (var i = 0; i < ids.Count - 1; i++)
        {
            var intersection = town.Streets[ids[i]].Position;
            var after = town.Streets[ids[i + 1]].Position;
            var incoming = i == 0 ? startDirection : (intersection - prior).Normalized;
            var outgoing = (after - intersection).Normalized;
            AddJunction(route, car, ids[i], incoming, outgoing, i == 0);
            // End in a clear mid-block bay, not inside the next junction's conflict box.
            if (i == ids.Count - 2)
            {
                if (specialArrival is not null)
                {
                    specialArrival(route, outgoing);
                    break;
                }
                var parkStart = bay!.Approach;
                route.Add(parkStart);
                car.ParkingStart = route.Length;
                ParkingManager.AddParkingCurve(route, parkStart, bay.Position, outgoing, true, bay.IsBicycle);
            }
            else route.Add(after + new Point(-outgoing.Z, outgoing.X) * ParkingManager.LaneOffset - outgoing * 4.4);
            prior = intersection;
        }
        car.Route = route; car.Distance = car.ParkOffset = 0;
        // Drivers choosing a different bay at a stop line keep their turn in the queue.
        if (source is not null) car.StopTime = 0;
        car.Passed.Clear(); car.Trip = route.Length > .1;
        car.DestinationNode = town.Parking.Lanes[lanePath[^1]].To;
        car.Status = car.Kind == "bicycle" ? "Cycling to the bicycle rack" : "Driving to a chosen destination";
    }

    /// <summary>
    /// Appends a lane-aligned turn and records its stop and exit distances.
    /// A towing vehicle uses a shorter curve handle on tight turns.
    /// </summary>
    /// <param name="route">Route that receives the approach, turn samples, and stop.</param>
    /// <param name="car">Vehicle whose heading and towing state constrain the turn.</param>
    /// <param name="node">Street node at the center of the junction.</param>
    /// <param name="incoming">Unit direction of travel toward the junction.</param>
    /// <param name="outgoing">Unit direction of travel leaving the junction.</param>
    /// <param name="first">Whether to omit the approach point if it is already behind the vehicle.</param>
    internal void AddJunction(Route route, Car car, int node, Point incoming, Point outgoing, bool first)
    {
        var intersection = town.Streets[node].Position;
        var before = intersection + new Point(-incoming.Z, incoming.X) * ParkingManager.LaneOffset - incoming * 4.4;
        var heading = Point.FromYaw(car.Yaw);
        if (!first || (before - car.Position).Dot(heading) > 0) route.Add(before);
        var stopDistance = route.Length + 4;
        var exit = intersection + new Point(-outgoing.Z, outgoing.X) * ParkingManager.LaneOffset + outgoing * 4.4;
        // The long truck needs a flat entry to clear parked cars beside
        // the stop line. Limit the handle to the inside turn's span so
        // the rear axle keeps moving forward under tow.
        var handle = 4d;
        if (car.Id == VehicleRecovery.Wrecker && town.Recovery.Dispatch is { Stage: RecoveryStage.Towing } && incoming != outgoing)
            handle = Math.Min(handle, 4.4 - ParkingManager.LaneOffset * incoming.Cross(outgoing));
        var c1 = before + incoming * handle; var c2 = exit - outgoing * handle;
        for (var k = 1; k <= 20; k++)
        {
            var t = k / 20.0; var u = 1 - t;
            route.Add(before * (u * u * u) + c1 * (3 * u * u * t) + c2 * (3 * u * t * t) + exit * (t * t * t));
        }
        // Measure exit clearance from the actual end of the turn.
        route.Stops.Add(new(node, stopDistance, Math.Abs(incoming.X) > .5, route.Length + (9 - 4.4)));
    }

    /// <summary>Appends a sampled cubic Bézier curve with endpoint headings taken from its tangents.</summary>
    /// <param name="route">Route to extend from the curve’s start.</param>
    /// <param name="a">Start point, excluded from the appended samples.</param>
    /// <param name="b">Control point defining the departure tangent.</param>
    /// <param name="c">Control point defining the arrival tangent.</param>
    /// <param name="d">End point, included as the last sample.</param>
    internal static void AddCurve(Route route, Point a, Point b, Point c, Point d)
    {
        for (var k = 1; k <= 32; k++)
        {
            var t = k / 32.0; var u = 1 - t;
            var tangent = k == 1 ? b - a : d - c;
            route.Add(a * (u * u * u) + b * (3 * u * u * t) + c * (3 * u * t * t) + d * (t * t * t),
                k is 1 or 32 ? Math.Atan2(tangent.X, tangent.Z) : null);
        }
    }

    /// <summary>Chooses a boarding or dismount point beside the vehicle or its bicycle rack.</summary>
    /// <param name="car">Vehicle being entered or left.</param>
    /// <returns>The pedestrian’s target position in world coordinates.</returns>
    internal Point VehicleDoorStand(Car car)
    {
        if (car.CurrentBay >= 0 && town.Parking.Bays[car.CurrentBay].IsBicycle) return Bicycles.BikeStand(town.Parking.Bays[car.CurrentBay]);
        var outward = new Point(-Math.Cos(car.Yaw), Math.Sin(car.Yaw));
        return car.Position + outward * (car.CurrentBay >= 0 && town.Parking.Bays[car.CurrentBay].Offset < 5.1 ? 1.7 : -1.7);
    }

    private static double HalfLength(string kind) =>
        kind == "delivery" ? 2.54 : kind == "fire" ? 2.44 : kind == "bicycle" ? 1.45 : 2.25;

    /// <summary>
    /// Builds an oriented vehicle footprint, accounting for the offset pivots of longer vehicles.
    /// </summary>
    /// <param name="position">World position of the vehicle’s pivot.</param>
    /// <param name="yaw">Heading in radians, measured from the positive Z axis toward positive X.</param>
    /// <param name="kind">Vehicle type controlling half-length, half-width, and pivot offset.</param>
    /// <returns>The footprint center, local axes, and half-extents in world units.</returns>
    internal static BodyHull VehicleHull(Point position, double yaw, string kind)
    {
        var forward = Point.FromYaw(yaw);
        var side = new Point(forward.Z, -forward.X);
        var shift = kind == "delivery" ? -.33 : kind == "fire" ? -.22 : 0;
        return new(position + forward * shift, forward, side, HalfLength(kind), kind == "bicycle" ? .6 : 1.21);
    }

    internal static bool InsideVehicle(Point point, Car car) => PointInsideVehicle(point, car.Position, car.Yaw, car.Kind);

    /// <summary>Measures a point’s clearance from a vehicle’s unpadded footprint.</summary>
    /// <param name="point">World position to test.</param>
    /// <param name="car">Vehicle at its current pose.</param>
    /// <returns>Largest signed gap along either local axis. Negative values are inside the footprint.</returns>
    internal static double VehicleClearance(Point point, Car car) =>
        VehicleClearance(point, VehicleHull(car.Position, car.Yaw, car.Kind));

    /// <summary>Projects a point onto both axes of a precomputed vehicle footprint.</summary>
    /// <param name="point">World position to test.</param>
    /// <param name="hull">Vehicle footprint without the extra pedestrian margin.</param>
    /// <returns>Largest signed gap from the two axis bounds, with zero on the boundary.</returns>
    internal static double VehicleClearance(Point point, in BodyHull hull)
    {
        var delta = point - hull.Center;
        return Math.Max(Math.Abs(delta.Dot(hull.Forward)) - hull.Length,
            Math.Abs(delta.Dot(hull.Side)) - hull.Width);
    }

    /// <summary>
    /// Tests a point against a vehicle pose, discarding distant points before building the footprint.
    /// </summary>
    /// <param name="point">World position to test.</param>
    /// <param name="position">Vehicle pivot in world coordinates.</param>
    /// <param name="yaw">Vehicle heading in radians.</param>
    /// <param name="kind">Vehicle type used to choose the footprint dimensions.</param>
    /// <returns>True when the point lies within the footprint plus the pedestrian clearance margin.</returns>
    internal static bool PointInsideVehicle(Point point, Point position, double yaw, string kind)
    {
        // Even the delivery van's furthest padded corner is within 3.4 units
        // of its pivot. Only nearby points need the rotated footprint test.
        if (Math.Abs(point.X - position.X) > 4 || Math.Abs(point.Z - position.Z) > 4) return false;
        return PointInsideVehicle(point, VehicleHull(position, yaw, kind));
    }

    /// <summary>Tests pedestrian clearance along both local axes of a vehicle.</summary>
    /// <param name="point">World position to test.</param>
    /// <param name="hull">Oriented footprint of the vehicle.</param>
    /// <returns>True if the point lies strictly inside the footprint expanded by 0.15 world units on each side.</returns>
    internal static bool PointInsideVehicle(Point point, in BodyHull hull)
    {
        var delta = point - hull.Center;
        return Math.Abs(delta.Dot(hull.Forward)) < hull.Length + .15 &&
            Math.Abs(delta.Dot(hull.Side)) < hull.Width + .15;
    }

    /// <summary>Tests whether two vehicle poses leave enough clearance for movement or parking.</summary>
    /// <param name="a">First vehicle’s pivot position.</param>
    /// <param name="yawA">First heading in radians.</param>
    /// <param name="b">Second vehicle’s pivot position.</param>
    /// <param name="yawB">Second heading in radians.</param>
    /// <param name="kindA">Type determining the first vehicle’s dimensions.</param>
    /// <param name="kindB">Type determining the second vehicle’s dimensions.</param>
    /// <returns>True if the two oriented footprints overlap or violate the required gap.</returns>
    internal static bool VehicleFootprintsOverlap(Point a, double yawA, Point b, double yawB, string kindA = "sedan", string kindB = "sedan")
    {
        // Most bay comparisons are across town. Build rotated footprints only for neighbors.
        if (!BodyHull.WithinReach(a, b)) return false;
        return VehicleFootprintsOverlap(VehicleHull(a, yawA, kindA), VehicleHull(b, yawB, kindB));
    }

    /// <summary>Tests the forward and lateral axes of both vehicles for a separating gap.</summary>
    /// <param name="hullA">First oriented vehicle footprint.</param>
    /// <param name="hullB">Second oriented vehicle footprint.</param>
    /// <returns>True when no axis separates the footprints by at least 0.05 world units.</returns>
    internal static bool VehicleFootprintsOverlap(in BodyHull hullA, in BodyHull hullB)
    {
        var delta = hullB.Center - hullA.Center;
        // Both bodies contribute two axes. Stack storage avoids a heap array
        // per pair while preserving the exact projection and clearance limits.
        ReadOnlySpan<Point> axes = stackalloc Point[] { hullA.Forward, hullA.Side, hullB.Forward, hullB.Side };
        foreach (var axis in axes)
        {
            if (Math.Abs(delta.Dot(axis)) >= hullA.ProjectedRadius(axis) + hullB.ProjectedRadius(axis) + .05) return false;
        }
        return true;
    }

    // Bicycles, the patrol wagon and the wrecker retain their own pace.
    internal static double DriverPace(Car car) => car.Kind == "bicycle" || car.Id is PoliceDispatch.Wagon or VehicleRecovery.Wrecker ? 1 : 1.1;

    /// <summary>Sets the minimum spacing between vehicle pivots when following traffic.</summary>
    /// <param name="car">Following vehicle. A bicycle can queue more closely behind short vehicles.</param>
    /// <param name="leader">Vehicle ahead, whose body length can limit the rider’s approach.</param>
    /// <returns>Required longitudinal separation in world units.</returns>
    internal static double FollowingDistance(Car car, Car leader) =>
        car.Kind == "bicycle" && leader.Kind is not ("delivery" or "fire")
            ? HalfLength(car.Kind) + HalfLength(leader.Kind) : 4.5;

    /// <summary>
    /// Applies the Intelligent Driver Model to the requested speed, driver traits,
    /// and gaps and relative speeds of vehicles ahead.
    /// </summary>
    /// <param name="car">Vehicle whose current speed, owner, and cruising speed determine the response.</param>
    /// <param name="forward">Unit vector along the current heading, used to identify traffic ahead.</param>
    /// <param name="desired">Target speed in world units per simulation second after applying traffic controls.</param>
    /// <param name="dt">Duration of the acceleration or braking step in simulation seconds.</param>
    /// <returns>Proposed nonnegative speed before the final movement clearance checks.</returns>
    internal double DriverVelocity(Car car, Point forward, double desired, double dt)
    {
        if (desired < .02) return Math.Max(0, car.Velocity - 5.5 * dt);
        // Out-of-town drivers have a neutral style and no local resident ID.
        var traits = car.OwnerId >= 0 ? intelligence!.Residents[car.OwnerId].Personality : null;
        var pace = DriverPace(car);
        var acceleration = pace * (1.4 + (traits?.RiskTolerance ?? .5));
        if (car.Distance < car.Route.AccelerateUntil && car.Kind != "bicycle") acceleration *= 1.25;
        // Take slightly closer gaps at a given speed. Leave the minimum
        // bumper distance and collision checks unchanged.
        var headway = (.8 + (traits?.Patience ?? .5) * .8 + (traits?.Conscientiousness ?? .5) * .3) * (pace > 1 ? .95 : 1);
        // Only relative speed and gap depend on the other driver. Keep the
        // original division order near braking thresholds for replay stability.
        var speedHeadway = car.Velocity * headway;
        var brakingDivisor = 2 * Math.Sqrt(acceleration * 2.5);
        var term = 0.0;
        foreach (var other in NearbyCars(car.Position, 18))
        {
            if (other == car) continue;
            var offset = other.Position - car.Position;
            var ahead = offset.Dot(forward);
            var lateral = Math.Abs(offset.Cross(forward));
            if (ahead <= 0 || lateral >= 1.6 || Math.Cos(other.Yaw - car.Yaw) < .5) continue;
            // A locked bicycle 3.8 m along this rail isn't leading the rider
            // into traffic. During an admitted pull-out the curved path and
            // each next pose are checked against both bicycles' actual hulls.
            if (car.Kind == "bicycle" && car.ManeuverUntil > car.Distance &&
                other.Kind == "bicycle" && other.CurrentBay >= 0 && other.Velocity == 0) continue;
            // The padded hulls include .4 m beyond the nominal body lengths.
            var gap = Math.Max(.05, ahead - (FollowingDistance(car, other) - .4));
            var wanted = .6 + Math.Max(0, speedHeadway + car.Velocity * (car.Velocity - other.Velocity) / brakingDivisor);
            term = Math.Max(term, Math.Pow(wanted / gap, 2));
        }
        var change = acceleration * (1 - Math.Pow(car.Velocity / Math.Max(.1, desired), 4) - term);
        return Math.Clamp(car.Velocity + Math.Clamp(change, -5.5, acceleration) * dt, 0, car.Cruise);
    }

    /// <summary>
    /// Indexes active road users and pedestrians outside buildings and vehicles.
    /// Refreshes the yielding-driver flag used to decide whether pedestrians need to give way.
    /// </summary>
    internal void RebuildSpatialIndex()
    {
        // Rebuild twice per tick, before walkers move and again before cars move.
        // Clearing each cell keeps its storage for the next pass. Record yielding
        // drivers here so walkers can skip the courtesy search when none exist.
        carCells.Clear();
        residentCells.Clear();
        hasYieldingDriver = false;
        foreach (var car in town.Visitors.ActiveRoadUsers())
        {
            AddCell(carCells, car.Position, car);
            if (car.Status == "Yielding to a neighbor") hasYieldingDriver = true;
        }
        var evacuees = town.Events.Incidents.Fire.Current?.Evacuees;
        for (var i = 0; i < town.Population; i++)
        {
            var n = town.Residents[i];
            if (n.VehicleId.HasValue || n.VisitStage == "inside") continue;
            // A balcony can project over a parking space. Restore street clearance
            // as soon as the resident descends below the first landing.
            if (evacuees != null && evacuees.TryGetValue(i, out var person) &&
                (person.Pose == "awaitingExit" || person.Height >= 3.9)) continue;
            AddCell(residentCells, n.Position, n);
        }
    }

    /// <summary>Checks the entire proposed step against vehicles along the segment.</summary>
    /// <param name="origin">Current pedestrian position used to select nearby cells.</param>
    /// <param name="next">Proposed world position to test against each vehicle footprint.</param>
    /// <param name="except">Optional vehicle to ignore, for example the one the pedestrian is leaving.</param>
    /// <returns>True when a vehicle blocks any part of the step.</returns>
    internal bool VehicleBlocksStep(Point origin, Point next, Car? except = null)
    {
        var lastX = (int)Math.Floor((Math.Max(origin.X, next.X) + 6) / CellSize);
        var lastZ = (int)Math.Floor((Math.Max(origin.Z, next.Z) + 6) / CellSize);
        var firstZ = (int)Math.Floor((Math.Min(origin.Z, next.Z) - 6) / CellSize);
        for (var x = (int)Math.Floor((Math.Min(origin.X, next.X) - 6) / CellSize); x <= lastX; x++)
            for (var z = firstZ; z <= lastZ; z++)
                if (carCells.Get(x, z) is { } nearby)
                    foreach (var car in nearby)
                        if (car != except && !WalkDetours.WalkingBodyClear(origin, next, car)) return true;
        return false;
    }
    private static void AddCell<T>(SpatialCells<T> cells, Point point, T value) =>
        cells.Add((int)Math.Floor(point.X / CellSize), (int)Math.Floor(point.Z / CellSize), value);

    /// <summary>
    /// Enumerates spatial cells intersecting the search square. Callers apply any exact distance test.
    /// </summary>
    /// <typeparam name="T">Type of road user stored in the grid.</typeparam>
    /// <param name="cells">Spatial index to search.</param>
    /// <param name="point">Center of the search square in world coordinates.</param>
    /// <param name="range">Half the square’s side length in world units.</param>
    /// <returns>All entries in the selected cells, including candidates outside the requested range.</returns>
    private static IEnumerable<T> QueryCells<T>(SpatialCells<T> cells, Point point, double range)
    {
        var lastX = (int)Math.Floor((point.X + range) / CellSize);
        var lastZ = (int)Math.Floor((point.Z + range) / CellSize);
        var firstZ = (int)Math.Floor((point.Z - range) / CellSize);
        for (var x = (int)Math.Floor((point.X - range) / CellSize); x <= lastX; x++)
            for (var z = firstZ; z <= lastZ; z++)
                if (cells.Get(x, z) is { } items) foreach (var item in items) yield return item;
    }

    /// <summary>Selects vehicles for local traffic checks.</summary>
    /// <param name="point">Center of the search area.</param>
    /// <param name="range">Half-width of the search square in world units.</param>
    /// <returns>Candidates from intersecting cells, or all active, placed cars on the original map.</returns>
    internal IEnumerable<Car> NearbyCars(Point point, double range) => town.Autonomous ? QueryCells(carCells, point, range) : town.Cars.Take(town.Traffic).Where(c => !c.Pending);

    /// <summary>Selects pedestrians for local clearance checks.</summary>
    /// <param name="point">Center of the search area.</param>
    /// <param name="range">Half-width of the search square in world units.</param>
    /// <returns>Outdoor pedestrians in intersecting cells, or all active residents on the original map.</returns>
    internal IEnumerable<Resident> NearbyResidents(Point point, double range) => town.Autonomous ? QueryCells(residentCells, point, range) : town.Residents.Take(town.Population);
    private TrainPose TrainState()
    {
        var pose = PhysicalTrainSchedule.Sample(town.Elapsed);
        return new(pose.X, pose.Velocity, pose.Visible, pose.State.ToString());
    }

    internal string EventTitle(TownEvent e) => e.Kind == "breakdown" && e.TargetId is int id && town.Recovery.Repairs.TryGetValue(id, out var job)
        ? town.Recovery.RepairTitle(job) : e.Kind != "train" ? e.Title :
        Train.Title(town.Scheduled.Mail.MailHours);
}
