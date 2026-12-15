using Americana.Simulation.Intelligence;

namespace Americana.Simulation;

/// <summary>
/// Physical execution for the cognitive society. The intelligence engine chooses goals;
/// this layer owns poses, collision admission, lane routing and walking/vehicle transitions.
/// </summary>
public sealed partial class TownSimulation
{
    private readonly bool autonomous;
    private IntelligenceWorld? intelligence;
    private double motionRemainder;
    private double cognitiveRandomness = .5, cognitiveSociability = 1, cognitiveEvents = 1;
    private string debugMode = "none";
    private readonly Dictionary<(bool Road, int Start, int Goal), int[]> pathCache = [];
    private readonly Dictionary<(int X, int Z), List<Car>> carCells = [];
    private bool hasYieldingDriver;
    private readonly Dictionary<(int X, int Z), List<Neighbor>> residentCells = [];
    private readonly HashSet<int> brokenVehicles = [];
    // These fixed-capacity value buffers belong to this town. No published snapshot
    // or public callback may retain a reference to the slots we overwrite next tick.
    private AgentSample[] observedPeople = [];
    private VehicleSample[] observedVehicles = [];
    private AgentObservation[]? callbackObservations;
    private double[]? crowdingTriples;
    private bool awaitingCrowding;
    private const double FixedStep = .05;
    // Only the calendar advances at one minute per simulation second. Motion,
    // signals, trains and animations continue to use elapsed simulation time.
    internal const double TownHoursPerSecond = 1.0 / 60;
    private const double CellSize = 8;
    private static readonly Point[] PropCarPositions = TownLayout.ParkedScenery.Select(c => new Point(c.X, c.Z)).ToArray();

    private void InitializeSociety(int seed)
    {
        incidentRandom = new(SeededRandom.Derive(seed, 612_000));
        untilFire = incidentRandom.Between(1, 23);
        accidentRandom = new(SeededRandom.Derive(seed, 613_000));
        untilAccident = accidentRandom.Between(1, 23);
        visitorRandom = new(SeededRandom.Derive(seed, 607_000));
        intelligence = new(seed, neighbors.Count, cars.Count, expanded: true)
        {
            FaultPriority = FaultPriority,
            QueueApproach = QueueApproach,
            BicycleUnhelpful = BicycleUnhelpful,
            InviteGathering = (title, x, z, station) => invitations.Add((title, new(x, z), station)),
            Inspecting = id => inspections.ContainsKey(id) || IsRecoveryDuty(id) || IsPoliceDuty(id)
        };
        observedPeople = new AgentSample[neighbors.Count];
        observedVehicles = new VehicleSample[cars.Count];
        // Curb exclusions must see every doorway before any bay is allocated.
        foreach (var (position, outward) in new[]
        {
            (new Point(28.12, -10), new Point(-1, 0)),
            (new Point(28.12, 10), new Point(-1, 0)),
            (new Point(33, -28.12), new Point(0, 1)),
            (new Point(-33, -27.95), new Point(0, 1))
        })
        {
            var corner = walks.Take(StreetCornerCount).MinBy(n => n.Position.Distance(position))!;
            walks.Add(new(walks.Count, position, true) { Outward = outward });
            Connect(walks, corner.Id, walks.Count - 1);
        }
        ConnectNeighborhoodEntrances();
        IndexIndoorDoors(intelligence);
        ConnectActivityPaths();
        SetUpHomes(intelligence);
        BuildParkingAndLanes();
        SetUpPolice();
        foreach (var resident in intelligence.Residents)
            if (resident.VehicleId is { } vehicle) cars[vehicle].OwnerId = resident.Id;
        foreach (var car in cars)
        {
            if (car.Id >= traffic) { car.Pending = true; car.Parking = true; continue; }
            var owner = InitialParkingTarget(car);
            var bay = parkingBays.Where(b => CanUseBay(car, b) && b.CarId < 0 && cars.Where(c => c.Id < car.Id && !c.Pending)
                .All(c => !VehicleFootprintsOverlap(b.Position, b.Yaw, c.Position, c.Yaw, car.Kind, c.Kind)))
                .MinBy(b => b.Position.Distance(owner));
            if (bay is null) { car.Pending = true; continue; }
            bay.CarId = car.Id; car.CurrentBay = bay.Id;
            car.Position = bay.Position; car.Yaw = bay.Yaw; car.Pending = false;
            car.Route = new Route(); car.Route.Add(bay.Position); car.Route.Add(bay.Position + bay.Direction);
            car.Distance = 0; car.Passed.Clear(); car.Parking = true;
        }
        var schoolCorners = walks.Take(StreetCornerCount)
            .Where(w => w.Position.Distance(SchoolGate) < 41).ToArray();
        foreach (var resident in intelligence.Residents)
        {
            var n = neighbors[resident.Id];
            n.Name = resident.Name; n.Role = resident.Role;
            n.Female = resident.Id == 4 || resident.Id % 2 == 1;
            if (n.Id == Mechanic) n.Node = walks.Single(w => w.Entrance && w.Position == new Point(33, 33.4)).Id;
            // Keep young pedestrians within walking distance of school and the green.
            if (resident.Appearance!.Category == "child" && walks[n.Node].Position.Distance(SchoolGate) > 57)
                n.Node = schoolCorners[n.Id % schoolCorners.Length].Id;
            n.Position = walks[n.Node].Position;
            if (OnShift(n.Id)) ArriveDuringClockJump(n, policeDoor);
            if (resident.VehicleId is { } id)
            {
                cars[id].OwnerId = resident.Id;
                cars[id].Cruise = DriverPace(cars[id]) * (2.8 + resident.Personality.RiskTolerance * 1.5 - resident.Personality.Conscientiousness * .2);
                cars[id].Parking = true;
                cars[id].Status = "Parked · waiting for its owner";
                if (cars[id].Kind == "bicycle") cars[id].Status = BikeStatus(cars[id]);
            }
        }
    }

    public InspectorReport? Inspect(string id, bool detailed = true)
    {
        if (intelligence is null) return null;
        var parts = id.Split('-');
        if (parts.Length != 2 || !int.TryParse(parts[1], out var index)) return null;
        var report = parts[0] switch
        {
            "person" when index >= 0 && index < neighbors.Count => intelligence.Inspect(index, detailed),
            "car" when index >= 0 && index < cars.Count => intelligence.InspectVehicle(index, detailed),
            _ => null
        };
        if (report is not null && parts[0] == "person")
        {
            if (intelligence.Assigned(index)) report = PersonalStory(index, report);
            if (neighbors[index].Role == "walker" || homes[index].Phase != HomePhase.Away)
                report = report with { HomeRoutine = HomeRoutine(index) };
        }
        if (report is not null && parts[0] == "person" && inspections.ContainsKey(index))
            report = report with { Behavior = "Roadside inspection", StoryReason = neighbors[index].State };
        if (report is not null && parts[0] == "person" && intelligence.Custody.TryGetValue(index, out var release))
        {
            var minutes = (int)Math.Ceiling(Math.Max(0, release - elapsed) * TownHoursPerSecond * 60);
            report = report with { Behavior = "In the holding cell", Destination = "Maplewood Police Station",
                StoryReason = $"Release in {minutes / 60}h {minutes % 60:00}m of town time." };
        }
        else if (report is not null && parts[0] == "person" && neighbors[index].Activity == "police")
            report = report with { Behavior = neighbors[index].Role == "officer" ? "On police duty" : "Police incident",
                StoryReason = intelligence.GetCurrentIntent(index).Narrative };
        if (report is not null && parts[0] == "car" && index == Wagon)
        {
            var riders = cars[index].Occupants.Select(id => new InspectorRow(
                neighbors[id].Role == "officer" ? "Officer" : "Passenger", neighbors[id].Name)).ToArray();
            report = new($"car-{index}", "Maplewood police wagon", "Maplewood Police Station", cars[index].Status,
                cars[index].Status, [new("On board", riders)], StoryReason: cars[index].Status);
        }
        if (report is not null && parts[0] == "car" && inspections.TryGetValue(cars[index].OwnerId, out var owner))
            report = report with { Behavior = owner.Car.Status, StoryReason = neighbors[owner.Car.OwnerId].State };
        if (report is not null && parts[0] == "car" && cars[index].Kind == "bicycle")
            report = BikeReport(cars[index], report);
        if (report is not null && parts[0] == "car" && (index == Wrecker || repairs.ContainsKey(index)))
            report = report with { Behavior = cars[index].Status, StoryReason = index == Wrecker
                ? "On call for Miller’s Service Station." : RepairTitle(repairs[index]) };
        if (!detailed) return report;
        if (parts[0] == "person" && report is not null)
        {
            var resident = intelligence.Residents[index]; var intent = intelligence.GetIntent(index);
            var room = Apartments().FirstOrDefault(a => a.ResidentId == index);
            report = report with { Sections = report.Sections.Append(new InspectorSection("Life in the neighborhood", new InspectorRow[]
            {
                new("Composed appearance", $"{resident.Appearance!.Category}; height {resident.Appearance.Height:F2}, width {resident.Appearance.Width:F2}"),
                new("Head / body / legs / footwear", $"{resident.Appearance.Head} / {resident.Appearance.Body} / {resident.Appearance.Legs} / {resident.Appearance.Footwear}"),
                new("Carrying", intent.CarriedItem.Length == 0 ? "Empty hands" : intent.CarriedItem),
                new("Home address", resident.Home.Name),
                new("Room state", room is null ? "Family home" : room.Sleeping ? "Home · asleep · lamp off" : room.Occupied ? "Home · awake · lamp on" : "Away · lamp off")
            })).ToArray() };
        }
        if (parts[0] == "car" && report is not null)
        {
            var c = cars[index];
            var blocker = c.BlockedBy < 0 ? null : RoadUser(c.BlockedBy);
            var upcoming = UpcomingStop(c);
            var admission = upcoming is null ? "No upcoming junction" :
                $"Exit room {HasExitRoom(c, upcoming)}; corridor conflict {ManeuverBlocksJunction(c, upcoming)}; " +
                (reservations.TryGetValue(upcoming.Node, out var slot)
                    ? $"holder {slot.Car}, occupied {OccupiesIntersection(slot.Car, upcoming.Node)}, vehicle until {slot.VehiclesUntil:F1}, foot until {slot.PedestriansUntil:F1}"
                    : "No reservation");
            report = report with { Sections = report.Sections.Concat(new[]
            {
                new InspectorSection("Live road and parking telemetry", new InspectorRow[]
                {
                    new("Owner identity", c.Id == Wagon ? "Maplewood Police Department" : $"Resident {c.OwnerId}: {neighbors[c.OwnerId].Name}"),
                    new("Occupants", string.Join(", ", c.Occupants.Select(id => neighbors[id].Name))),
                    new("Pose / speed", $"{c.Position.X:F2}, {c.Position.Z:F2} / {c.Velocity:F2} world units/s"),
                    new("Destination", $"{c.TripX:F1}, {c.TripZ:F1}; road node {c.DestinationNode}"),
                    new("Route remaining", $"{Math.Max(0, c.Route.Length - c.Distance):F1} world units"),
                    new("Clearance blocker", blocker is null || blocker.Pending ? "None" : $"Vehicle {c.BlockedBy}: {blocker.Kind} at {blocker.Position.X:F2}, {blocker.Position.Z:F2}, yaw {blocker.Yaw:F2}; this yaw {c.Yaw:F2}"),
                    new("Parking reservations", $"Current bay {c.CurrentBay}, destination bay {c.TargetBay}; awaiting space: {c.AwaitingBay}"),
                    new("Junction wait", $"{c.StopTime:F1} seconds; held: {string.Join(", ", c.Passed)}"),
                    new("Junction admission", admission),
                    new("Physical pedestrian clearance", string.Join("; ", NearbyResidents(c.Position, 7).Where(n =>
                        PointInsideVehicle(n.Position, c.Route.At(Math.Min(c.Route.Length, c.Distance + .05)).Position,
                            c.Route.At(Math.Min(c.Route.Length, c.Distance + .05)).Yaw, c.Kind))
                        .Select(n => $"{n.Id} at {n.Position.X:F3},{n.Position.Z:F3}; crossing {n.Crossing}; {n.State}; path {string.Join(",", n.Path)}; courtesy " +
                            (n.CourtesyPoint is { } refuge ? $"{refuge.X:F3},{refuge.Z:F3}" : "None")))),
                    new("Exit lane neighbors", upcoming is null ? "" : string.Join("; ", NearbyCars(c.Route.At((upcoming.Distance + 9) % c.Route.Length).Position, 7)
                        .Where(other => other != c).Select(other => $"{other.Id} at {other.Position.X:F2},{other.Position.Z:F2}, yaw {other.Yaw:F2}: {other.Status}; held {string.Join(",", other.Passed)}"))),
                    new("Pedestrian hold", string.Join("; ", neighbors.Take(population).Where(n => n.Crossing &&
                        c.Route.Stops.Any(s => s.Distance > c.Distance - 2 && s.Distance < c.Distance + 16 && n.Node / 4 == s.Node))
                        .Select(n => $"{n.Id} at {n.Position.X:F2},{n.Position.Z:F2}: {n.State}, moving {n.Walking}; path {string.Join(",", n.Path)}; " +
                            $"blocked by {string.Join(",", cars.Take(traffic).Where(other => !other.Pending && n.Path.Count > 0 &&
                                InsideVehicle(n.Position + (walks[n.Path[0]].Position - n.Position).Normalized * .05, other))
                                .Select(other => $"{other.Id} at {other.Position.X:F2},{other.Position.Z:F2}"))}"))),
                    new("Parking corridor", $"Progress {c.Distance:F2}; claimed {c.ManeuverStart:F2}–{c.ManeuverUntil:F2}; departure ends {c.DepartureEnd:F2}; parking begins {c.ParkingStart:F2}"),
                    new("Driver dynamics", "Intelligent Driver Model; personality acceleration/headway; oldest-feasible intersection admission")
                })
            }).ToArray() };
        }
        return report;
    }

    public string ExportMemory() => intelligence?.ExportMemory() ?? "";
    public sealed record SocietyIncident(string Id, string Kind, int? TargetId, bool Resolved, string Resolution, double Started, double Expires,
        string Title = "", double X = 0, double Z = 0, int KnownBy = 0);
    public SocietyIncident[] GetIncidents() => intelligence?.Events.Select(e =>
    {
        var position = e.Kind == "breakdown" && e.TargetId is int id && repairs.ContainsKey(id)
            ? cars[id].Position : new Point(e.X, e.Z);
        var title = e.Resolved ? e.Title : EventTitle(e);
        if (!e.Resolved && e.Kind is "fight" or "arrest")
        {
            var focus = PoliceTarget(e);
            position = focus.Position;
            title = focus.Title;
        }
        return new SocietyIncident(e.Id, e.Kind, e.TargetId, e.Resolved, e.Resolution,
            e.Started, e.Expires, title, position.X, position.Z, e.KnownBy);
    }).Concat(performances.Values).Concat(localIncidents.Values).ToArray() ?? [];
    public void ImportMemory(string json)
    {
        if (intelligence is null) return;
        intelligence.ImportMemory(json);
        ResetIncidents();
        ResetOutsideTraffic();
        gatherings.Clear();
        invitations.Clear();
        RetireRecoveries(reset: true);
        intelligence.SetWeather(weather);
        intelligence.RetireTraffic(TripInProgress, reset: true);
        ResetDay();
        SetUpHomes(intelligence);
        elapsed = intelligence.Elapsed; motionRemainder = 0;
        ResetPolice();
        // Rebuild temporary appointments at the saved hour. A seed switch can
        // still supply the user's current clock before the first snapshot.
        previousClock = double.NaN;
        Configure("time", intelligence.Hour);
        intelligence.Configure("randomness", cognitiveRandomness);
        intelligence.Configure("sociability", cognitiveSociability);
        intelligence.Configure("eventFrequency", cognitiveEvents);
    }
    public void SetFocus(double x, double z)
    {
        if (double.IsFinite(x) && double.IsFinite(z)) intelligence?.SetFocus(x, z);
    }

    private IntelligenceWorld PrepareSocietyAdvance(double realSeconds)
    {
        // The worker queues commands. Reject re-entry from a C# callback before
        // it can change the clock or overwrite the step awaiting helper results.
        if (awaitingCrowding) throw new InvalidOperationException("A crowding calculation is still in progress.");
        var brain = intelligence ?? throw new InvalidOperationException("The society has not been initialized.");
        // Keep fractional time between calls so physical and cognitive updates always use complete fixed steps.
        motionRemainder += paused ? 0 : Math.Clamp(realSeconds, 0, .35) * speed;
        PrepareActiveAgents(population);
        // Place households, commuters and the first supplier before the first
        // decision, even if the renderer's first frame already includes time.
        if (closingSeek) RefreshSchedule(brain);
        else if (openingMorning && manualTimeChange)
        {
            RefreshSchedule(brain);
            UpdateDeliveries();
        }
        return brain;
    }

    private Snapshot AdvanceSociety(double realSeconds)
    {
        var brain = PrepareSocietyAdvance(realSeconds);
        while (motionRemainder + 1e-9 >= FixedStep)
        {
            BeginSocietyStep();
            FinishSocietyStep(brain, null);
        }
        return SocietySnapshot(brain);
    }

    /// <summary>
    /// Advance one fixed step at a time. Each callback owns its observation array
    /// and may keep it. Return null to count nearby residents locally for that step.
    /// </summary>
    public Task<Snapshot> AdvanceParallel(double realSeconds, Func<AgentObservation[], Task<int[]?>> calculateCrowding) =>
        AdvanceWithHelpers(realSeconds, calculateCrowding, static town => town.CopyCallbackObservations());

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

    // Only the internal worker borrows the packed buffer. It must finish reading
    // before completing the task, so no per-step observation snapshot is needed.
    internal Task<Snapshot> AdvancePacked(double realSeconds, Func<double[], Task<int[]?>> calculateCrowding) =>
        AdvanceWithHelpers(realSeconds, calculateCrowding, static town => town.PackCrowding());

    private double[] PackCrowding()
    {
        var buffer = crowdingTriples ??= new double[observedPeople.Length * Crowding.Stride];
        Crowding.Pack(observedPeople, buffer);
        return buffer;
    }

    private async Task<Snapshot> AdvanceWithHelpers<T>(double realSeconds, Func<T[], Task<int[]?>> calculateCrowding,
        Func<TownSimulation, T[]> prepareInput)
    {
        ArgumentNullException.ThrowIfNull(calculateCrowding);
        if (!autonomous) return Advance(realSeconds);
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

    private void BeginSocietyStep()
    {
        motionRemainder -= FixedStep;
        elapsed += FixedStep;
        AdvanceClock(FixedStep);
        StepThroughTraffic();
        PrepareActiveAgents(population);
        // Everyone decides from the same pre-movement positions. Moving even one
        // resident here would make later decisions depend on update order.
        RebuildSpatialIndex();
        // Fill every slot, including inactive residents, so cognition sees changes
        // in density and can age needs without allocating a record for each actor.
        foreach (var n in neighbors)
        {
            var active = n.Id < population;
            var inside = n.VisitStage == "inside";
            observedPeople[n.Id] = new(n.Id, n.Position.X, n.Position.Z, active, n.Walking, inside, n.VehicleId, n.State);
        }
        foreach (var c in cars)
        {
            var active = c.Id < traffic && !c.Pending;
            var parked = c.Parking && c.Velocity < .1 && !c.AwaitingBay && c.Id != serviceCar;
            observedVehicles[c.Id] = new(c.Id, c.OwnerId, c.Position.X, c.Position.Z, c.Velocity, active, parked, c.Broken, c.Status, c.Yaw);
        }
    }

    private void FinishSocietyStep(IntelligenceWorld brain, int[]? crowdCounts)
    {
        UpdateFuelService(brain);
        brain.StepSamples(FixedStep, elapsed, hour, weather, population, observedPeople, observedVehicles, crowdCounts);
        UpdateWorkshop(brain);
        var skipShift = manualTimeChange && previousClock != ClockHour;
        UpdateDay(brain);
        UpdateDeliveries();
        UpdatePolice(brain, skipShift);
        UpdateGatherings(brain);
        UpdateIncidents();
        foreach (var n in neighbors.Take(population)) MoveResident(n, FixedStep);
        StepPepper();
        // Vehicles must check clearance against resident positions after their movement.
        RebuildSpatialIndex();
        brokenVehicles.Clear();
        foreach (var incident in brain.Events)
            if (incident is { Kind: "breakdown", TargetId: int id, Resolved: false } && incident.Expires > elapsed)
                brokenVehicles.Add(id);
        foreach (var c in cars.Take(traffic).Where(c => !c.Pending))
            if (!MoveRecovery(c)) MoveOwnedVehicle(c, FixedStep);
        StepVisitors(FixedStep);
    }

    private void RefreshSchedule(IntelligenceWorld brain)
    {
        // Reconstruct the scene without spending any motion or bubble time.
        brain.SetClockWhilePaused(ClockHour, weather);
        var skipShift = manualTimeChange && previousClock != ClockHour;
        UpdateDay(brain);
        UpdatePolice(brain, skipShift, refreshOnly: true);
        UpdateGatherings(brain, refreshOnly: true);
        foreach (var n in neighbors.Take(population))
        {
            var intent = brain.GetCurrentIntent(n.Id);
            if (!brain.Assigned(n.Id) && n.Activity == intent.Activity) continue;
            n.Activity = intent.Activity;
            n.State = intent.Narrative;
        }
    }

    private Snapshot SocietySnapshot(IntelligenceWorld brain)
    {
        if (manualTimeChange || paused && (previousPopulation.HasValue || lastWet != Wet))
            RefreshSchedule(brain);
        else if (paused && dayChanged && performances.Count > 0)
            UpdateProgram(ClockHour, Wet, refreshOnly: true);
        // The renderer and worker delta encoder can both hold the previous frame.
        // Copy moving poses and occupants here. Only stable identity data is shared.
        return new(hour, elapsed, weather, paused, speed,
            cars.Select(c => new CarPose(c.Id, c.Kind, c.Position.X, c.Position.Z, c.Yaw, c.Reversing ? -c.Velocity : c.Velocity, c.Status,
                c.Id < traffic && !c.Pending, c.Turn, c.OwnerId, c.Occupants.ToArray(), c.Broken, c.Revision,
                inspections.GetValueOrDefault(c.OwnerId)?.Hood ?? 0,
                c.Trip && !c.Broken && !c.Pending && c.Occupants.Count > 0 && !AtPump(c), c.Id == Wagon && PoliceResponding,
                c.Id == Wagon && policeRun is { Stage: PoliceStage.Boarding, People.Length: > 0 })).ToArray(),
            neighbors.Select(n => new NeighborPose(n.Id, n.Name, n.Role, n.Female, n.Position.X, n.Position.Z, n.Yaw,
                n.State, n.Phase, n.Id < population, n.Walking, n.VisitStage == "inside" || n.VehicleId.HasValue,
                n.ActionProgress, n.VehicleId, n.Activity, "", n.Revision,
                brain.Residents[n.Id].Appearance,
                n.Activity is "pupil" or "leaving" or "home" ? "schoolbook" : brain.GetCarriedItem(n.Id), GetActivity(n.Id))).ToArray(),
            SnapshotDebugView(), TrainState(), Layout, Apartments(), GetPlaceHours(),
            Layout.SignalSites.Select(s => TownLayout.SignalPhaseAt(s.Node, elapsed)).ToArray(), FuelServiceSnapshot(), Moments(), NightRounds(), WorkshopSnapshot(),
            GroundMarks(), PepperPose(), VisitorSnapshot(), FireSnapshot());
    }

    private void MoveResident(Neighbor n, double dt)
    {
        var start = n.Position;
        var child = intelligence!.Residents[n.Id].Appearance!.Category == "child";
        // A smooth rhythm unique to the walker, independent of frame rate and the random stream.
        var rhythm = .65 * Math.Sin(elapsed * (.56 + .45 * n.Pace) + n.Id * 2.4)
                   + .35 * Math.Sin(elapsed * (.24 + .12 * n.Pace) + n.Id * 1.7);
        n.PaceFactor = 1 + (child ? .14 : .08) * rhythm;
        StepResident(n, dt);
        // The renderer uses this phase for both feet and arms. Follow the actual
        // distance, including short steps in a group or at the end of a path.
        n.Phase += n.Walking ? start.Distance(n.Position) / .875 : dt;
    }

    private void StepResident(Neighbor n, double dt)
    {
        var intent = intelligence!.GetCurrentIntent(n.Id);
        n.Activity = intent.Activity;
        n.Walking = false;
        if (impact?.Person == n) { MoveImpact(impact); return; }
        if (fire != null && MoveEvacuee(n)) return;
        if (n.Id == cars[Wrecker].OwnerId && WreckerAvailable)
        {
            n.State = cars[Wrecker].Status;
            return;
        }
        if (inspections.TryGetValue(n.Id, out var inspection)) { MoveInspector(n, inspection, dt); return; }
        if (n.Crossing && n.Path.Count > 0) { FollowWalkingPath(n, dt, true); return; }
        if (n.VehicleId == Wagon)
        {
            n.Position = cars[Wagon].Position;
            n.Yaw = cars[Wagon].Yaw;
            n.State = intent.Narrative;
            return;
        }
        if (n.VisitStage == "inside" && MoveInsideVenue(n, dt)) return;
        if (intent.Activity == "nightwalk" && n.VisitStage.Length == 0 && StepNightWalk(n, ref dt)) return;
        dt = GroupStep(n, dt);
        // Once the car has parked, the attendant can leave the refuge used during its approach.
        if (n.Id == Mechanic && serviceCar >= 0 && AtPump(cars[serviceCar])) n.CourtesyPoint = null;
        else if (!n.VehicleId.HasValue && n.VisitStage.Length == 0 && GiveDriverRoom(n, dt)) return;
        if (!n.VehicleId.HasValue && n.VisitStage.Length == 0 && HoldForPepper(n)) return;
        if (intent.Activity == "gathering") { StepGathering(n, intent, dt); return; }
        if (intent.Activity == "police" && n.VisitStage.Length == 0 && StepPolice(n, intent, dt)) return;
        if (n.Path.Count > 0 && n.Position.Distance(walks[n.Node].Position) > .12)
        { FollowWalkingPath(n, dt, true); return; }
        if (AttendFuelPump(n, dt)) return;
        if (CollectMotor(n, dt)) return;
        if (n.VehicleId is { } riding)
        {
            var vehicle = cars[riding];
            n.Position = vehicle.Position; n.Yaw = vehicle.Yaw;
            if (AtPump(vehicle))
            {
                n.State = fillingSince < 0 ? "Waiting at Miller’s" : "Getting gasoline at Miller’s";
                return;
            }
            n.State = vehicle.Trip ? "Driving to a destination" : "Parking and stepping out";
            if (vehicle.Kind == "bicycle") n.State = vehicle.Trip ? "Cycling to the bicycle rack" : "Locking the bicycle";
            if (!vehicle.Trip && !vehicle.AwaitingBay && vehicle.Velocity < .1 && elapsed > vehicle.StayUntil)
            {
                var exit = VehicleDoorStand(vehicle);
                if (VehicleBlocksStep(exit, exit, vehicle)) return;
                vehicle.Occupants.Remove(n.Id); n.VehicleId = null; n.Position = exit;
                n.Node = NearestWalkNode(exit);
                n.GoalNode = -1; n.Path = ArraySegment<int>.Empty; n.State = "Leaving the vehicle";
                if (vehicle.Kind == "bicycle") n.State = "Walking from the bicycle rack";
                LeaveCommuteVehicle(n, vehicle, intent);
            }
            return;
        }
        var destination = new Point(intent.DestinationX, intent.DestinationZ);
        if (intent.Activity == "deliver" && intent.MailboxIndex is { } mailbox && mailbox >= 0 && mailbox < mailboxNodes.Count)
            destination = walks[mailboxNodes[mailbox]].Position;
        var boarding = intent.WantsVehicle && intent.VehicleId is { } id && id != Wagon && id < traffic && !cars[id].Pending;
        Car? car = boarding ? cars[intent.VehicleId!.Value] : null;
        if (car is not null)
        {
            if (car.Trip || car.Broken) { n.State = "Waiting for the vehicle"; return; }
            destination = VehicleDoorStand(car);
            if (n.Position.Distance(destination) < (car.Kind == "bicycle" ? .35 : 1.1) && n.Path.Count == 0)
            {
                n.State = car.Kind == "bicycle" ? "Unlocking the bicycle" : "Entering the vehicle";
                if (car.Kind == "bicycle") n.Yaw = Math.Atan2(car.Position.X - n.Position.X, car.Position.Z - n.Position.Z);
                car.Boarding += dt;
                if (car.Boarding >= 1.2)
                {
                    car.Boarding = 0; car.Occupants.Add(n.Id); n.VehicleId = car.Id;
                    StartJourney(car, new Point(intent.DestinationX, intent.DestinationZ));
                    n.Position = car.Position; n.Path = ArraySegment<int>.Empty; n.GoalNode = -1;
                }
                return;
            }
        }
        if (n.VisitStage.Length > 0)
        {
            var door = walks[n.Node];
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
                n.State = DoorAction(n, n.Node, true); n.Walking = true;
                n.Yaw = Math.Atan2(-door.Outward.X, -door.Outward.Z);
                var entering = door.Position - door.Outward * (n.ActionProgress * 1.15);
                if (NearbyCars(entering, 6).Any(c => InsideVehicle(entering, c) &&
                    (VehicleClearance(entering, c) < 0 || VehicleClearance(entering, c) < VehicleClearance(n.Position, c))))
                { n.Wait += dt; n.Walking = false; n.State = "Waiting for a vehicle to clear the doorway"; return; }
                n.Position = entering;
                if (n.Wait == 0) { n.Aisle = 0; n.VisitStage = "inside"; }
            }
            else if (n.VisitStage == "inside")
            {
                n.State = InsideStory(n, intent);
                var leaving = n.Wait == 0 && (!intent.Inside || n.Position.Distance(destination) > 3);
                if (!WalkInterior(n, intent, leaving, dt) && leaving)
                { n.VisitStage = "exiting"; n.Wait = 1.2; }
            }
            else
            {
                n.State = DoorAction(n, n.Node, false); n.Walking = true;
                n.Yaw = Math.Atan2(door.Outward.X, door.Outward.Z);
                var exiting = door.Position - door.Outward * ((1 - n.ActionProgress) * 1.15);
                if (VehicleBlocksStep(exiting, exiting))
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
                // Yielding to a car can leave the last visited node several
                // doors behind. Enter the building at the actual destination.
                if (walks[n.Node].Position.Distance(destination) > .4)
                    n.Node = NearestWalkNode(destination);
                if (walks[n.Node].Entrance && n.Position.Distance(walks[n.Node].Position) < 2)
                {
                    n.VisitStage = "entering";
                    n.Wait = 1.2;
                    n.State = DoorAction(n, n.Node, true);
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
            else if (duties.TryGetValue(n.Id, out var appointment))
            {
                n.Yaw = appointment.Yaw;
                n.State = intent.Narrative;
            }
            else if (intent.PartnerId is { } partner)
            {
                var direction = neighbors[partner].Position - n.Position;
                n.Yaw = Math.Atan2(direction.X, direction.Z);
            }
            n.ActionProgress = intent.ActionProgress;
            if (intent.Gesture == "delivering")
            {
                n.State = "Delivering a letter";
                if (intent.Activity != "daypost") n.Yaw = Math.PI;
            }
            return;
        }
        if (intent.Activity is "usher" or "moviegoer" && intent.Travelling && StepInLine(n, destination, dt))
            return;
        // Walking nodes are fixed after initialization; reuse only an exact destination match.
        var slot = boarding ? null : intelligence.ReservedSlot(n.Id);
        if (n.CachedGoalDestination != destination)
        {
            n.CachedGoalNode = slot is null ? NearestWalkNode(destination) : activityApproaches[slot.Id];
            n.CachedGoalDestination = destination;
        }
        var goal = n.CachedGoalNode;
        // Finish a committed crossing before allowing cognition to change the physical route.
        if (goal != n.GoalNode && !n.Crossing)
        {
            n.GoalNode = goal;
            if (n.Path.Count == 0) n.Node = NearestWalkNode(n.Position);
            // A walker between nodes must return to the start of the path.
            // Skip that first node only when already standing on it.
            var path = new ArraySegment<int>(FindPath(walks, n.Node, goal));
            n.Path = n.Position.Distance(walks[n.Node].Position) > .12 ? path : path.Slice(1);
        }
        if (n.Path.Count > 0) { FollowWalkingPath(n, dt, true); return; }
        if (n.Detour.Count > 0 && WalkDetour(n, destination, dt)) return;
        if (SkirtSleeper(n, destination, dt)) return;
        var delta = destination - n.Position;
        var next = n.Position + delta.Normalized * Math.Min(delta.Length, n.WalkingPace * dt);
        var tolerance = slot is not null || n.Id == Mechanic ||
            intent.Activity is "nightpost" or "daypost" or "usher" or "moviegoer" or "opening" or "closing" or "leaving" or "recess" or "band" or "audience" or "garden" ? .01 : .25;
        if (delta.Length > tolerance && !VehicleBlocksStep(next, next))
        {
            n.Walking = true; n.State = car is null ? "walking" : car.Kind == "bicycle" ? "Walking to the bicycle rack" : "Walking to the vehicle";
            n.Yaw = Math.Atan2(delta.X, delta.Z); n.Position = next;
        }
        else if (delta.Length <= tolerance || !WalkDetour(n, destination, dt)) n.State = intent.Gesture.Length > 0 ? intent.Gesture : intent.Narrative;
    }

    private void MoveOwnedVehicle(Car car, double dt)
    {
        car.Broken = brokenVehicles.Contains(car.Id);
        if (inspections.ContainsKey(car.OwnerId))
        {
            car.Status = neighbors[car.OwnerId].State;
            car.Velocity = 0;
            return;
        }
        if (car.Broken)
        {
            if (car.Trip && car.Passed.Any(id => car.Position.Distance(streets[id].Position) < 9))
            {
                MoveCar(car, dt, population); car.Status = "Coasting clear of the junction";
                foreach (var occupant in car.Occupants) neighbors[occupant].Position = car.Position;
            }
            else
            {
                car.ManeuverUntil = 0;
                car.Velocity = Math.Max(0, car.Velocity - 5.5 * dt);
                car.Status = "Breakdown · waiting for assistance";
                if (car.Velocity == 0 && car.Occupants.Count > 0) TryInspect(car);
            }
            return;
        }
        if (AtPump(car))
        {
            car.Status = fillingSince < 0 ? "Waiting for the attendant" : "Refueling at Miller’s";
            return;
        }
        if (car.AwaitingBay && car.Occupants.Count > 0)
        {
            if (elapsed - car.AwaitingSince > 15)
            {
                car.AwaitingBay = false; car.Parking = true; car.StayUntil = elapsed + 1.2;
                car.Status = "No parking available · continuing on foot"; return;
            }
            if (elapsed > car.RetryAt) { car.RetryAt = elapsed + 1; PlanTrip(car, new(car.TripX, car.TripZ)); }
            if (car.AwaitingBay) { car.Status = "Waiting for an available destination bay"; return; }
        }
        if (car.Occupants.Count == 0 || !car.Trip)
        {
            car.Velocity = 0; car.Parking = true;
            if (car.Kind == "bicycle" && (car.OwnerId >= population || neighbors[car.OwnerId].State != "Unlocking the bicycle"))
                car.Boarding = 0;
            car.Status = car.Kind == "bicycle" ? BikeStatus(car) : car.Id == Wagon ? WagonStatus :
                homes[car.OwnerId].Commute is { Phase: CommutePhase.Outbound or CommutePhase.Working } trip &&
                    trip.WorkBay == car.CurrentBay ? "Parked · owner at work" :
                "Parked · owner on an errand";
            return;
        }

        car.Parking = false;
        if (!AdmitManeuver(car)) { WaitForManeuver(car); return; }
        // A departure can reserve a junction before reaching its nine-unit radius.
        // Keep that admission until the car has crossed and left its approach.
        foreach (var node in car.Passed.Where(id => !OccupiesIntersection(car.Id, id)).ToArray()) car.Passed.Remove(node);
        if (brokenVehicles.Count != 0 || car.StopTime >= 30) TryAlternateParking(car);
        MoveCar(car, dt, population);
        if (car.Kind == "bicycle" && car.Status == "Cruising through Maplewood") car.Status = "Cycling through Maplewood";
        // Finish a centimeter-close curb arrival at its last collision-safe pose.
        if (car.TargetBay >= 0 && car.Distance >= car.ParkingStart &&
            car.Route.Length - car.Distance < .05 && car.Position.Distance(parkingBays[car.TargetBay].Position) < .05)
        { car.Trip = false; car.Velocity = 0; }
        if (car.CurrentBay >= 0 && car.Distance >= car.DepartureEnd)
        { parkingBays[car.CurrentBay].CarId = -1; car.CurrentBay = -1; }
        if (!car.Trip)
        {
            car.CurrentBay = car.TargetBay; car.TargetBay = -1;
            car.Passed.Clear(); car.ManeuverUntil = 0;
            car.Parking = true; car.StayUntil = elapsed + 1.2;
            car.Status = car.Kind == "bicycle" ? BikeStatus(car) : "Parking at the destination";
        }
        foreach (var occupant in car.Occupants) neighbors[occupant].Position = car.Position;
    }

    private void RetireInactivePairs()
    {
        RetireInspections();
        RetireRecoveries(reset: false);
        if (serviceCar >= 0 && (serviceCar >= traffic || cars[serviceCar].OwnerId >= population))
            EndService(intelligence!);
        foreach (var car in cars.Where(c => c.Id >= traffic || c.Occupants.Any(id => id >= population)))
        {
            foreach (var id in car.Occupants)
            {
                var n = neighbors[id];
                var corner = walks.Take(StreetCornerCount).OrderBy(w => w.Position.Distance(car.Position))
                    .First(w => ActiveRoadUsers().All(c => c == car || !InsideVehicle(w.Position, c)));
                n.VehicleId = null; n.Position = corner.Position; n.Node = corner.Id;
                n.Path = ArraySegment<int>.Empty; n.GoalNode = -1; n.Crossing = n.Walking = false;
                n.State = "Trip interrupted · safely on the sidewalk"; n.Revision++;
            }
            car.Occupants.Clear(); car.Trip = false; car.Velocity = 0; car.Pending = true; car.Revision++;
            car.Broken = false;
            car.AwaitingBay = false;
            foreach (var bay in parkingBays.Where(b => b.CarId == car.Id)) bay.CarId = -1;
            car.CurrentBay = car.TargetBay = -1;
            foreach (var node in reservations.Where(p => p.Value.Car == car.Id).Select(p => p.Key).ToArray()) reservations.Remove(node);
        }
        RetirePoliceCall();
        UpdateGatherings(intelligence!, refreshOnly: true);
        intelligence!.RetireTraffic(id => repairs.ContainsKey(id) || TripInProgress(id), reset: false);
    }

    private bool SafeParkingSpace(Car car, ParkingBay bay) =>
        bay.CarId < 0 && CanUseBay(car, bay) &&
        ActiveRoadUsers().Where(c => c != car).All(c =>
            !VehicleFootprintsOverlap(bay.Position, bay.Yaw, c.Position, c.Yaw, car.Kind, c.Kind)) &&
        neighbors.Take(population).Where(n => !n.VehicleId.HasValue).All(n =>
            car.Id == Wrecker && n.Id == car.OwnerId && n.Position == TowStand || n.Position.Distance(bay.Position) > 3);

    private void PlaceParkedVehicle(Car car, ParkingBay bay)
    {
        if (car.CurrentBay >= 0) parkingBays[car.CurrentBay].CarId = -1;
        bay.CarId = car.Id; car.CurrentBay = bay.Id; car.TargetBay = -1;
        car.Position = bay.Position; car.Yaw = bay.Yaw; car.Distance = 0;
        car.Velocity = car.StopTime = car.ParkOffset = car.Boarding = 0;
        car.Trip = car.AwaitingBay = false;
        car.Passed.Clear(); car.Pending = false; car.Parking = true; car.Revision++;
        if (car.Kind == "bicycle") car.Status = BikeStatus(car);
        car.Route = new Route(); car.Route.Add(bay.Position); car.Route.Add(bay.Position + bay.Direction);
    }

    private void PrepareSocietyPopulation()
    {
        foreach (var car in cars.Take(traffic).Where(c => c.Pending))
        {
            var target = InitialParkingTarget(car);
            var bay = parkingBays.Where(b => SafeParkingSpace(car, b)).MinBy(b => b.Position.Distance(target));
            if (bay is not null) PlaceParkedVehicle(car, bay);
        }
        foreach (var n in neighbors.Skip(lastPopulation).Take(Math.Max(0, population - lastPopulation)).Where(n => n.Crossing))
        {
            if (!ActiveRoadUsers().Any(c => InsideVehicle(n.Position, c))) continue;
            var corner = walks.Skip(n.Node / 4 * 4).Take(4).First(w => ActiveRoadUsers().All(c => !InsideVehicle(w.Position, c)));
            n.Node = corner.Id; n.Position = corner.Position; n.Crossing = n.Walking = false;
            n.Path = ArraySegment<int>.Empty; n.GoalNode = -1; n.Revision++;
        }
        PrepareWrecker();
        lastPopulation = population; lastTraffic = traffic;
    }

    private void PlanTrip(Car car, Point destination, ParkingBay? preferredBay = null)
    {
        car.TripX = destination.X; car.TripZ = destination.Z;
        var bay = preferredBay ?? (car.Kind == "bicycle" ? NearestBikeSpace(car, destination) :
            parkingBays.Where(b => CanUseBay(car, b) && b.CarId < 0 && cars.Take(traffic).Where(c => c != car && !c.Pending).All(c => !VehicleFootprintsOverlap(b.Position, b.Yaw, c.Position, c.Yaw, car.Kind, c.Kind)))
                .MinBy(b => b.Position.Distance(destination)));
        // Another rider can claim the last nearby slot between deciding and
        // boarding. Leave the bicycle at its original rail and walk this errand.
        if (car.Kind == "bicycle" && bay is null)
        {
            car.AwaitingBay = car.Trip = false;
            car.Parking = true;
            car.StayUntil = elapsed;
            return;
        }
        if (bay is null || car.CurrentBay < 0) { if (!car.AwaitingBay) car.AwaitingSince = elapsed; car.AwaitingBay = true; car.Trip = false; return; }
        var source = parkingBays[car.CurrentBay];
        var start = source.LaneId;
        var lanePath = FindLanePath(start, bay.LaneId);
        // A pullout near a junction can commit the first turn before the
        // driver reaches a stop line. Avoid routing straight into a breakdown.
        if (lanePath.Count > 2 && repairs.Values.Any(j => j.Stage <= Stage.Hitching && j.Lane.Id == lanePath[1]) &&
            ServicePath(lanes[start], lanes[bay.LaneId]) is { Length: > 1 } clearPath)
            lanePath = clearPath;
        // A same-lane bay behind the car requires a legal circuit, not a reverse teleport.
        if (lanePath.Count < 2) { car.AwaitingBay = true; car.Trip = false; return; }
        FollowLanes(car, lanePath, bay, source);
    }

    private void FollowLanes(Car car, IReadOnlyList<int> lanePath, ParkingBay? bay, ParkingBay? source,
        Action<Route, Point>? specialArrival = null, bool fromGarage = false)
    {
        var heading = new Point(Math.Sin(car.Yaw), Math.Cos(car.Yaw));
        if (bay is not null) bay.CarId = car.Id;
        car.TargetBay = bay?.Id ?? -1; car.AwaitingBay = false;
        car.AwaitingSince = -1;
        var ids = lanePath.Skip(1).Select(id => lanes[id].From).Append(lanes[lanePath[^1]].To).ToList();
        var route = new Route(); route.Add(car.Position);
        var startDirection = lanes[lanePath[0]].Direction;
        if (source is not null) AddParkingCurve(route, car.Position, source.Exit, startDirection, false, source.IsBicycle);
        if (fromGarage) AddGarageExit(route, car.Position);
        car.DepartureEnd = route.Length;
        car.ParkingStart = double.MaxValue; car.ManeuverUntil = 0; car.ManeuverRetry = 0;
        var prior = car.Position - heading * 12;
        for (var i = 0; i < ids.Count - 1; i++)
        {
            var intersection = streets[ids[i]].Position;
            var after = streets[ids[i + 1]].Position;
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
                AddParkingCurve(route, parkStart, bay.Position, outgoing, true, bay.IsBicycle);
            }
            else route.Add(after + new Point(-outgoing.Z, outgoing.X) * LaneOffset - outgoing * 4.4);
            prior = intersection;
        }
        car.Route = route; car.Distance = car.ParkOffset = 0;
        // Drivers choosing a different bay at a stop line keep their turn in the queue.
        if (source is not null) car.StopTime = 0;
        car.Passed.Clear(); car.Trip = route.Length > .1;
        car.DestinationNode = lanes[lanePath[^1]].To;
        car.Status = car.Kind == "bicycle" ? "Cycling to the bicycle rack" : "Driving to a chosen destination";
    }

    // All traffic takes the same signed lane, stop line and turning arc,
    // including when the previous or next segment leads out of town.
    private void AddJunction(Route route, Car car, int node, Point incoming, Point outgoing, bool first)
    {
        var intersection = streets[node].Position;
        var before = intersection + new Point(-incoming.Z, incoming.X) * LaneOffset - incoming * 4.4;
        var heading = new Point(Math.Sin(car.Yaw), Math.Cos(car.Yaw));
        if (!first || (before - car.Position).X * heading.X + (before - car.Position).Z * heading.Z > 0) route.Add(before);
        var stopDistance = route.Length + 4;
        var exit = intersection + new Point(-outgoing.Z, outgoing.X) * LaneOffset + outgoing * 4.4;
        // The long truck needs a flat entry to clear parked cars beside
        // the stop line. Limit the handle to the inside turn's span so
        // the rear axle keeps moving forward under tow.
        var handle = 4d;
        if (car.Id == Wrecker && dispatch is { Stage: Stage.Towing } && incoming != outgoing)
            handle = Math.Min(handle, 4.4 - LaneOffset * (incoming.X * outgoing.Z - incoming.Z * outgoing.X));
        var c1 = before + incoming * handle; var c2 = exit - outgoing * handle;
        for (var k = 1; k <= 20; k++)
        {
            var t = k / 20.0; var u = 1 - t;
            route.Add(before * (u * u * u) + c1 * (3 * u * u * t) + c2 * (3 * u * t * t) + exit * (t * t * t));
        }
        // Measure exit clearance from the actual end of the turn.
        route.Stops.Add(new(node, stopDistance, Math.Abs(incoming.X) > .5, route.Length + (9 - 4.4)));
    }

    private static void AddCurve(Route route, Point a, Point b, Point c, Point d)
    {
        for (var k = 1; k <= 32; k++)
        {
            var t = k / 32.0; var u = 1 - t;
            var tangent = k == 1 ? b - a : d - c;
            route.Add(a * (u * u * u) + b * (3 * u * u * t) + c * (3 * u * t * t) + d * (t * t * t),
                k is 1 or 32 ? Math.Atan2(tangent.X, tangent.Z) : null);
        }
    }

    private Point VehicleDoorStand(Car car)
    {
        if (car.CurrentBay >= 0 && parkingBays[car.CurrentBay].IsBicycle) return BikeStand(parkingBays[car.CurrentBay]);
        var outward = new Point(-Math.Cos(car.Yaw), Math.Sin(car.Yaw));
        return car.Position + outward * (car.CurrentBay >= 0 && parkingBays[car.CurrentBay].Offset < 5.1 ? 1.7 : -1.7);
    }

    private readonly record struct BodyHull(Point Center, Point Forward, Point Side, double Length, double Width);

    private static BodyHull VehicleHull(Point position, double yaw, string kind)
    {
        var forward = new Point(Math.Sin(yaw), Math.Cos(yaw)); var side = new Point(forward.Z, -forward.X);
        var shift = kind == "delivery" ? -.33 : kind == "fire" ? -.22 : 0;
        return new(position + forward * shift, forward, side, kind == "delivery" ? 2.54 : kind == "fire" ? 2.44 : kind == "bicycle" ? 1.45 : 2.25, kind == "bicycle" ? .6 : 1.21);
    }

    private static bool InsideVehicle(Point point, Car car) => PointInsideVehicle(point, car.Position, car.Yaw, car.Kind);
    private static double VehicleClearance(Point point, Car car) =>
        VehicleClearance(point, VehicleHull(car.Position, car.Yaw, car.Kind));
    private static double VehicleClearance(Point point, in BodyHull hull)
    {
        var delta = point - hull.Center;
        return Math.Max(Math.Abs(delta.X * hull.Forward.X + delta.Z * hull.Forward.Z) - hull.Length,
            Math.Abs(delta.X * hull.Side.X + delta.Z * hull.Side.Z) - hull.Width);
    }
    private static bool PointInsideVehicle(Point point, Point position, double yaw, string kind)
    {
        // Even the delivery van's furthest padded corner is within 3.4 units
        // of its pivot. Only nearby points need the rotated footprint test.
        if (Math.Abs(point.X - position.X) > 4 || Math.Abs(point.Z - position.Z) > 4) return false;
        return PointInsideVehicle(point, VehicleHull(position, yaw, kind));
    }
    private static bool PointInsideVehicle(Point point, in BodyHull hull)
    {
        var delta = point - hull.Center;
        return Math.Abs(delta.X * hull.Forward.X + delta.Z * hull.Forward.Z) < hull.Length + .15 &&
            Math.Abs(delta.X * hull.Side.X + delta.Z * hull.Side.Z) < hull.Width + .15;
    }

    private static bool VehicleFootprintsOverlap(Point a, double yawA, Point b, double yawB, string kindA = "sedan", string kindB = "sedan") =>
        VehicleFootprintsOverlap(VehicleHull(a, yawA, kindA), VehicleHull(b, yawB, kindB));

    private static bool VehicleFootprintsOverlap(in BodyHull hullA, in BodyHull hullB)
    {
        var delta = hullB.Center - hullA.Center;
        static double Dot(Point p, Point q) => p.X * q.X + p.Z * q.Z;
        // Both bodies contribute two axes. Stack storage avoids a heap array
        // per pair while preserving the exact projection and clearance limits.
        ReadOnlySpan<Point> axes = stackalloc Point[] { hullA.Forward, hullA.Side, hullB.Forward, hullB.Side };
        foreach (var axis in axes)
        {
            var extentA = hullA.Length * Math.Abs(Dot(hullA.Forward, axis)) + hullA.Width * Math.Abs(Dot(hullA.Side, axis));
            var extentB = hullB.Length * Math.Abs(Dot(hullB.Forward, axis)) + hullB.Width * Math.Abs(Dot(hullB.Side, axis));
            if (Math.Abs(Dot(delta, axis)) >= extentA + extentB + .05) return false;
        }
        return true;
    }

    // Bicycles, the patrol wagon and the wrecker retain their own pace.
    private static double DriverPace(Car car) => car.Kind == "bicycle" || car.Id is Wagon or Wrecker ? 1 : 1.1;

    /// <summary>IDM: desired speed, personality headway, relative velocity and net bumper gap.</summary>
    private double DriverVelocity(Car car, Point forward, double desired, double dt)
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
            var ahead = offset.X * forward.X + offset.Z * forward.Z;
            var lateral = Math.Abs(offset.X * forward.Z - offset.Z * forward.X);
            if (ahead <= 0 || lateral >= 1.6 || Math.Cos(other.Yaw - car.Yaw) < .5) continue;
            // A locked bicycle 3.8 m along this rail isn't leading the rider
            // into traffic. During an admitted pull-out the curved path and
            // each next pose are checked against both bicycles' actual hulls.
            if (car.Kind == "bicycle" && car.ManeuverUntil > car.Distance &&
                other.Kind == "bicycle" && other.CurrentBay >= 0 && other.Velocity == 0) continue;
            var gap = Math.Max(.05, ahead - 4.1);
            var wanted = .6 + Math.Max(0, speedHeadway + car.Velocity * (car.Velocity - other.Velocity) / brakingDivisor);
            term = Math.Max(term, Math.Pow(wanted / gap, 2));
        }
        var change = acceleration * (1 - Math.Pow(car.Velocity / Math.Max(.1, desired), 4) - term);
        return Math.Clamp(car.Velocity + Math.Clamp(change, -5.5, acceleration) * dt, 0, car.Cruise);
    }

    private void RebuildSpatialIndex()
    {
        // Rebuild twice per tick, before walkers move and again before cars move.
        // Clearing each cell keeps its storage for the next pass. Record yielding
        // drivers here so walkers can skip the courtesy search when none exist.
        foreach (var items in carCells.Values) items.Clear();
        foreach (var items in residentCells.Values) items.Clear();
        hasYieldingDriver = false;
        foreach (var car in ActiveRoadUsers())
        {
            AddCell(carCells, car.Position, car);
            if (car.Status == "Yielding to a neighbor") hasYieldingDriver = true;
        }
        for (var i = 0; i < population; i++)
        {
            var n = neighbors[i];
            if (!n.VehicleId.HasValue && n.VisitStage != "inside") AddCell(residentCells, n.Position, n);
        }
    }

    // Scan the same cells as NearbyCars(origin, 6) and stop at the first
    // obstruction. This avoids a query and predicate allocation per walking step.
    // Test the proposed position against each car, even across a cell boundary.
    private bool VehicleBlocksStep(Point origin, Point next, Car? except = null)
    {
        var lastX = (int)Math.Floor((origin.X + 6) / CellSize);
        var lastZ = (int)Math.Floor((origin.Z + 6) / CellSize);
        var firstZ = (int)Math.Floor((origin.Z - 6) / CellSize);
        for (var x = (int)Math.Floor((origin.X - 6) / CellSize); x <= lastX; x++)
            for (var z = firstZ; z <= lastZ; z++)
                if (carCells.TryGetValue((x, z), out var nearby))
                    foreach (var car in nearby)
                        if (car != except && InsideVehicle(next, car)) return true;
        return false;
    }
    private static void AddCell<T>(Dictionary<(int, int), List<T>> cells, Point point, T value)
    {
        var key = ((int)Math.Floor(point.X / CellSize), (int)Math.Floor(point.Z / CellSize));
        if (!cells.TryGetValue(key, out var items)) cells[key] = items = [];
        items.Add(value);
    }
    private static IEnumerable<T> QueryCells<T>(Dictionary<(int, int), List<T>> cells, Point point, double range)
    {
        for (var x = (int)Math.Floor((point.X - range) / CellSize); x <= Math.Floor((point.X + range) / CellSize); x++)
            for (var z = (int)Math.Floor((point.Z - range) / CellSize); z <= Math.Floor((point.Z + range) / CellSize); z++)
                if (cells.TryGetValue((x, z), out var items)) foreach (var item in items) yield return item;
    }
    private IEnumerable<Car> NearbyCars(Point point, double range) => autonomous ? QueryCells(carCells, point, range) : cars.Take(traffic).Where(c => !c.Pending);
    private IEnumerable<Neighbor> NearbyResidents(Point point, double range) => autonomous ? QueryCells(residentCells, point, range) : neighbors.Take(population);

    public sealed record TrainPose(double X, double Velocity, bool Visible, string State);
    private TrainPose TrainState()
    {
        var pose = TrainSchedule.Sample(elapsed);
        return new(pose.X, pose.Velocity, pose.Visible, pose.State.ToString());
    }
}
