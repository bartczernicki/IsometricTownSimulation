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
    private readonly Dictionary<(int X, int Z), List<Neighbor>> residentCells = [];
    private const double FixedStep = .05;
    private const double CellSize = 8;
    private static readonly Point[] PropCarPositions = [new(-33, 13), new(30.5, 34), new(35.6, 35), new(40, -33), new(-40.5, 32)];

    private void InitializeSociety(int seed)
    {
        intelligence = new(seed, neighbors.Count, cars.Count, expanded: true);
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
        BuildParkingAndLanes();
        foreach (var resident in intelligence.Residents)
            if (resident.VehicleId is { } vehicle) cars[vehicle].OwnerId = resident.Id;
        foreach (var car in cars)
        {
            if (car.Id >= traffic) { car.Pending = true; car.Parking = true; continue; }
            var owner = neighbors[car.OwnerId].Position;
            var bay = parkingBays.Where(b => b.CarId < 0 && cars.Where(c => c.Id < car.Id && !c.Pending)
                .All(c => !VehicleFootprintsOverlap(b.Position, b.Yaw, c.Position, c.Yaw, car.Kind, c.Kind)))
                .MinBy(b => b.Position.Distance(owner));
            if (bay is null) { car.Pending = true; continue; }
            bay.CarId = car.Id; car.CurrentBay = bay.Id;
            car.Position = bay.Position; car.Yaw = bay.Yaw; car.Pending = false;
            car.Route = new Route(); car.Route.Add(bay.Position); car.Route.Add(bay.Position + bay.Direction);
            car.Distance = 0; car.Passed.Clear(); car.Parking = true;
        }
        foreach (var resident in intelligence.Residents)
        {
            var n = neighbors[resident.Id];
            n.Name = resident.Name; n.Role = resident.Role;
            n.Female = resident.Id == 4 || resident.Id % 2 == 1;
            n.Position = walks[n.Node].Position;
            if (resident.VehicleId is { } id)
            {
                cars[id].OwnerId = resident.Id;
                cars[id].Cruise = 2.8 + resident.Personality.RiskTolerance * 1.5 - resident.Personality.Conscientiousness * .2;
                cars[id].Parking = true;
                cars[id].Status = "Parked · waiting for its owner";
            }
        }
    }

    public InspectorReport? Inspect(string id)
    {
        if (intelligence is null) return null;
        var parts = id.Split('-');
        if (parts.Length != 2 || !int.TryParse(parts[1], out var index)) return null;
        var report = parts[0] switch
        {
            "person" when index >= 0 && index < neighbors.Count => intelligence.Inspect(index),
            "car" when index >= 0 && index < cars.Count => intelligence.InspectVehicle(index),
            _ => null
        };
        if (parts[0] == "person" && report is not null)
        {
            var resident = intelligence.Residents[index]; var intent = intelligence.GetIntent(index);
            var room = Apartments().FirstOrDefault(a => a.ResidentId == index);
            report = report with { Sections = report.Sections.Append(new InspectorSection("Life in the neighborhood", new InspectorRow[]
            {
                new("Composed appearance", $"{resident.Appearance!.Category}; height {resident.Appearance.Height:F2}, width {resident.Appearance.Width:F2}"),
                new("Head / body / legs / footwear", $"{resident.Appearance.Head} / {resident.Appearance.Body} / {resident.Appearance.Legs} / {resident.Appearance.Footwear}"),
                new("Carrying", intent.CarriedItem.Length == 0 ? "Empty hands" : intent.CarriedItem),
                new("Own apartment", resident.Home.Name),
                new("Room state", room is null ? "Family home" : room.Sleeping ? "Home · asleep · lamp off" : room.Occupied ? "Home · awake · lamp on" : "Away · lamp off")
            })).ToArray() };
        }
        if (parts[0] == "car" && report is not null)
        {
            var c = cars[index];
            var upcoming = c.Route.Stops.FirstOrDefault(s => s.Distance > c.Distance - 2 && s.Distance < c.Distance + 16);
            var admission = upcoming is null ? "No upcoming junction" :
                $"Exit room {HasExitRoom(c, upcoming)}; corridor conflict {ManeuverBlocksJunction(c, upcoming)}; " +
                (reservations.TryGetValue(upcoming.Node, out var slot)
                    ? $"holder {slot.Car}, occupied {OccupiesIntersection(slot.Car, upcoming.Node)}, vehicle until {slot.VehiclesUntil:F1}, foot until {slot.PedestriansUntil:F1}"
                    : "No reservation");
            report = report with { Sections = report.Sections.Concat(new[]
            {
                new InspectorSection("Live road and parking telemetry", new InspectorRow[]
                {
                    new("Owner identity", $"Resident {c.OwnerId}: {neighbors[c.OwnerId].Name}"),
                    new("Occupants", string.Join(", ", c.Occupants.Select(id => neighbors[id].Name))),
                    new("Pose / speed", $"{c.Position.X:F2}, {c.Position.Z:F2} / {c.Velocity:F2} world units/s"),
                    new("Destination", $"{c.TripX:F1}, {c.TripZ:F1}; road node {c.DestinationNode}"),
                    new("Route remaining", $"{Math.Max(0, c.Route.Length - c.Distance):F1} world units"),
                    new("Clearance blocker", c.BlockedBy < 0 ? "None" : $"Vehicle {c.BlockedBy}: {cars[c.BlockedBy].Kind} at {cars[c.BlockedBy].Position.X:F2}, {cars[c.BlockedBy].Position.Z:F2}, yaw {cars[c.BlockedBy].Yaw:F2}; this yaw {c.Yaw:F2}"),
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
    public sealed record SocietyIncident(string Id, string Kind, int? TargetId, bool Resolved, string Resolution, double Started, double Expires);
    public SocietyIncident[] GetIncidents() => intelligence?.Events.Select(e => new SocietyIncident(e.Id, e.Kind, e.TargetId, e.Resolved, e.Resolution, e.Started, e.Expires)).ToArray() ?? [];
    public void ImportMemory(string json)
    {
        if (intelligence is null) return;
        intelligence.ImportMemory(json);
        elapsed = intelligence.Elapsed; motionRemainder = 0;
        intelligence.Configure("randomness", cognitiveRandomness);
        intelligence.Configure("sociability", cognitiveSociability);
        intelligence.Configure("eventFrequency", cognitiveEvents);
    }
    public void SetFocus(double x, double z)
    {
        if (double.IsFinite(x) && double.IsFinite(z)) intelligence?.SetFocus(x, z);
    }

    private Snapshot AdvanceSociety(double realSeconds)
    {
        var brain = intelligence ?? throw new InvalidOperationException("The society has not been initialized.");
        // Keep fractional time between calls so physical and cognitive updates always use complete fixed steps.
        motionRemainder += paused ? 0 : Math.Clamp(realSeconds, 0, .35) * speed;
        PrepareActiveAgents(population);
        while (motionRemainder + 1e-9 >= FixedStep)
        {
            var (people, vehicles) = BeginSocietyStep();
            FinishSocietyStep(brain, people, vehicles, null);
        }
        return SocietySnapshot(brain);
    }

    public async Task<Snapshot> AdvanceParallel(double realSeconds, Func<AgentObservation[], Task<int[]?>> calculateCrowding)
    {
        ArgumentNullException.ThrowIfNull(calculateCrowding);
        if (!autonomous) return Advance(realSeconds);
        var brain = intelligence ?? throw new InvalidOperationException("The society has not been initialized.");
        motionRemainder += paused ? 0 : Math.Clamp(realSeconds, 0, .35) * speed;
        PrepareActiveAgents(population);
        while (motionRemainder + 1e-9 >= FixedStep)
        {
            var (people, vehicles) = BeginSocietyStep();
            // Helpers read this step's observations; the owner still commits the step in order.
            var counts = await calculateCrowding(people);
            FinishSocietyStep(brain, people, vehicles, counts);
        }
        return SocietySnapshot(brain);
    }

    private (AgentObservation[] People, VehicleObservation[] Vehicles) BeginSocietyStep()
    {
        motionRemainder -= FixedStep;
        elapsed += FixedStep;
        if (dayCycle) hour = (hour + FixedStep * .035) % 24;
        PrepareActiveAgents(population);
        // Capture the physical state before cognition chooses intents for this step.
        RebuildSpatialIndex();
        return (neighbors.Select(n => new AgentObservation(n.Id, n.Position.X, n.Position.Z,
                n.Id < population, n.Walking, n.VisitStage == "inside", n.VehicleId, n.State)).ToArray(),
            cars.Select(c => new VehicleObservation(c.Id, c.OwnerId, c.Position.X, c.Position.Z,
                c.Velocity, c.Id < traffic && !c.Pending, c.Parking && c.Velocity < .1 && !c.AwaitingBay, c.Broken, c.Status, c.Yaw)).ToArray());
    }

    private void FinishSocietyStep(IntelligenceWorld brain, AgentObservation[] people, VehicleObservation[] vehicles, int[]? crowdCounts)
    {
        brain.Step(FixedStep, elapsed, hour, weather, population, people, vehicles, crowdCounts);
        foreach (var n in neighbors.Take(population)) MoveResident(n, FixedStep);
        // Vehicles must check clearance against resident positions after their movement.
        RebuildSpatialIndex();
        foreach (var c in cars.Take(traffic).Where(c => !c.Pending)) MoveOwnedVehicle(c, FixedStep);
    }

    private Snapshot SocietySnapshot(IntelligenceWorld brain)
    {
        var visibleWeather = brain.Events.Any(e => e.Kind == "rain" && !e.Resolved && e.Expires > elapsed) ? "rain" : weather;
        return new(hour, elapsed, visibleWeather, paused, speed,
            cars.Select(c => new CarPose(c.Id, c.Kind, c.Position.X, c.Position.Z, c.Yaw, c.Reversing ? -c.Velocity : c.Velocity, c.Status,
                c.Id < traffic && !c.Pending, c.Turn, c.OwnerId, c.Occupants.ToArray(), c.Broken, c.Revision)).ToArray(),
            neighbors.Select(n => new NeighborPose(n.Id, n.Name, n.Role, n.Female, n.Position.X, n.Position.Z, n.Yaw,
                n.State, n.Phase, n.Id < population, n.Walking, n.VisitStage == "inside" || n.VehicleId.HasValue,
                n.ActionProgress, n.VehicleId, n.Activity, "", n.Revision,
                brain.Residents[n.Id].Appearance, brain.GetCarriedItem(n.Id))).ToArray(),
            MakeDebugView(), TrainState(), Layout, Apartments());
    }

    private void MoveResident(Neighbor n, double dt)
    {
        var intent = intelligence!.GetCurrentIntent(n.Id);
        n.Phase += dt; n.Walking = false; n.Activity = intent.Activity;
        if (n.Crossing && n.Path.Count > 0) { FollowWalkingPath(n, dt, true); return; }
        if (!n.VehicleId.HasValue && n.VisitStage.Length == 0 && GiveDriverRoom(n, dt)) return;
        if (n.Path.Count > 0 && n.Position.Distance(walks[n.Node].Position) > .12)
        { FollowWalkingPath(n, dt, true); return; }
        if (n.VehicleId is { } riding)
        {
            var vehicle = cars[riding];
            n.Position = vehicle.Position; n.Yaw = vehicle.Yaw;
            n.State = vehicle.Trip ? "Driving to a destination" : "Parking and stepping out";
            if (!vehicle.Trip && !vehicle.AwaitingBay && vehicle.Velocity < .1 && elapsed > vehicle.StayUntil)
            {
                var exit = VehicleDoorStand(vehicle);
                if (NearbyCars(exit, 6).Any(c => c != vehicle && InsideVehicle(exit, c))) return;
                vehicle.Occupants.Remove(n.Id); n.VehicleId = null; n.Position = exit;
                n.Node = walks.MinBy(w => w.Position.Distance(exit))!.Id;
                n.GoalNode = -1; n.Path.Clear(); n.State = "Leaving the vehicle";
            }
            return;
        }
        var destination = new Point(intent.DestinationX, intent.DestinationZ);
        if (intent.Activity == "deliver" && intent.MailboxIndex is { } mailbox && mailbox >= 0 && mailbox < mailboxNodes.Count)
            destination = walks[mailboxNodes[mailbox]].Position;
        var boarding = intent.WantsVehicle && intent.VehicleId is { } id && id < traffic && !cars[id].Pending;
        Car? car = boarding ? cars[intent.VehicleId!.Value] : null;
        if (car is not null)
        {
            if (car.Trip || car.Broken) { n.State = "Waiting for the vehicle"; return; }
            destination = VehicleDoorStand(car);
            if (n.Position.Distance(destination) < 1.1 && n.Path.Count == 0)
            {
                n.State = "Entering the vehicle";
                car.Boarding += dt;
                if (car.Boarding >= 1.2)
                {
                    car.Boarding = 0; car.Occupants.Add(n.Id); n.VehicleId = car.Id;
                    PlanTrip(car, new Point(intent.DestinationX, intent.DestinationZ));
                    n.Position = car.Position; n.Path.Clear(); n.GoalNode = -1;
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
                n.State = "Entering the shop"; n.Walking = true;
                n.Yaw = Math.Atan2(-door.Outward.X, -door.Outward.Z);
                var entering = door.Position - door.Outward * (n.ActionProgress * 1.15);
                if (NearbyCars(entering, 6).Any(c => InsideVehicle(entering, c) &&
                    (VehicleClearance(entering, c) < 0 || VehicleClearance(entering, c) < VehicleClearance(n.Position, c))))
                { n.Wait += dt; n.Walking = false; n.State = "Waiting for a vehicle to clear the doorway"; return; }
                n.Position = entering;
                if (n.Wait == 0) n.VisitStage = "inside";
            }
            else if (n.VisitStage == "inside")
            {
                n.State = "Inside the shop";
                if (n.Wait == 0 && (!intent.Inside || n.Position.Distance(destination) > 3))
                { n.VisitStage = "exiting"; n.Wait = 1.2; }
            }
            else
            {
                n.State = "Leaving the shop"; n.Walking = true;
                n.Yaw = Math.Atan2(door.Outward.X, door.Outward.Z);
                var exiting = door.Position - door.Outward * ((1 - n.ActionProgress) * 1.15);
                if (NearbyCars(exiting, 6).Any(c => InsideVehicle(exiting, c)))
                { n.VisitStage = "retreating"; n.Walking = false; n.State = "Waiting for a vehicle to clear the doorway"; return; }
                n.Position = exiting;
                if (n.Wait == 0) { n.VisitStage = ""; n.Position = door.Position; n.GoalNode = -1; }
            }
            return;
        }
        if (!intent.Travelling && n.Position.Distance(destination) < 2)
        {
            n.Path.Clear(); n.Crossing = false;
            if (intent.Inside && walks[n.Node].Entrance)
            { n.VisitStage = "entering"; n.Wait = 1.2; n.State = "Entering the shop"; return; }
            n.State = intent.Gesture.Length > 0 ? intent.Gesture : intent.Narrative;
            if (intent.PartnerId is { } partner)
            {
                var direction = neighbors[partner].Position - n.Position;
                n.Yaw = Math.Atan2(direction.X, direction.Z);
            }
            n.ActionProgress = intent.ActionProgress;
            if (intent.Gesture == "delivering") { n.State = "Delivering a letter"; n.Yaw = Math.PI; }
            return;
        }
        // Walking nodes are fixed after initialization; reuse only an exact destination match.
        if (n.CachedGoalDestination != destination)
        {
            n.CachedGoalNode = walks.MinBy(w => w.Position.Distance(destination))!.Id;
            n.CachedGoalDestination = destination;
        }
        var goal = n.CachedGoalNode;
        // Finish a committed crossing before allowing cognition to change the physical route.
        if (goal != n.GoalNode && !n.Crossing)
        {
            n.GoalNode = goal;
            if (n.Path.Count == 0) n.Node = walks.MinBy(w => w.Position.Distance(n.Position))!.Id;
            var path = FindPath(walks, n.Node, goal);
            n.Path = (n.Position.Distance(walks[n.Node].Position) > .12 ? path : path.Skip(1)).ToList();
        }
        if (n.Path.Count > 0) { FollowWalkingPath(n, dt, true); return; }
        if (n.Detour.Count > 0 && WalkDetour(n, destination, dt)) return;
        var delta = destination - n.Position;
        var next = n.Position + delta.Normalized * Math.Min(delta.Length, n.Pace * dt);
        if (delta.Length > .25 && !NearbyCars(next, 6).Any(c => InsideVehicle(next, c)))
        {
            n.Walking = true; n.State = car is null ? "walking" : "Walking to the vehicle";
            n.Yaw = Math.Atan2(delta.X, delta.Z); n.Position = next;
        }
        else if (delta.Length <= .25 || !WalkDetour(n, destination, dt)) n.State = intent.Gesture.Length > 0 ? intent.Gesture : intent.Narrative;
    }

    private void MoveOwnedVehicle(Car car, double dt)
    {
        car.Broken = intelligence!.Events.Any(e => e.Kind == "breakdown" && e.TargetId == car.Id && !e.Resolved && e.Expires > elapsed);
        if (car.Broken)
        {
            if (car.Trip && car.Passed.Any(id => car.Position.Distance(streets[id].Position) < 9))
            {
                MoveCar(car, dt, population); car.Status = "Coasting clear of the junction";
                foreach (var occupant in car.Occupants) neighbors[occupant].Position = car.Position;
            }
            else { car.ManeuverUntil = 0; car.Velocity = Math.Max(0, car.Velocity - 5.5 * dt); car.Status = "Breakdown · waiting for assistance"; }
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
            car.Velocity = 0; car.Parking = true; car.Status = "Parked · owner on an errand"; return;
        }

        car.Parking = false;
        if (!AdmitManeuver(car))
        { car.Velocity = 0; car.Status = "Waiting for a clear parking maneuver"; return; }
        foreach (var node in car.Passed.Where(id => car.Position.Distance(streets[id].Position) > 9).ToArray()) car.Passed.Remove(node);
        MoveCar(car, dt, population);
        // Finish a centimeter-close curb arrival at its last collision-safe pose.
        if (car.TargetBay >= 0 && car.Distance >= car.ParkingStart &&
            car.Route.Length - car.Distance < .05 && car.Position.Distance(parkingBays[car.TargetBay].Position) < .05)
        { car.Trip = false; car.Velocity = 0; }
        if (car.CurrentBay >= 0 && car.Distance >= car.DepartureEnd)
        { parkingBays[car.CurrentBay].CarId = -1; car.CurrentBay = -1; }
        if (!car.Trip)
        {
            car.CurrentBay = car.TargetBay; car.TargetBay = -1;
            car.Parking = true; car.StayUntil = elapsed + 1.2;
            car.Status = "Parking at the destination";
        }
        foreach (var occupant in car.Occupants) neighbors[occupant].Position = car.Position;
    }

    private void RetireInactivePairs()
    {
        foreach (var car in cars.Where(c => c.Id >= traffic || c.Occupants.Any(id => id >= population)))
        {
            foreach (var id in car.Occupants)
            {
                var n = neighbors[id];
                var corner = walks.Take(StreetCornerCount).OrderBy(w => w.Position.Distance(car.Position))
                    .First(w => cars.Take(traffic).Where(c => c != car && !c.Pending).All(c => !InsideVehicle(w.Position, c)));
                n.VehicleId = null; n.Position = corner.Position; n.Node = corner.Id;
                n.Path.Clear(); n.GoalNode = -1; n.Crossing = n.Walking = false;
                n.State = "Trip interrupted · safely on the sidewalk"; n.Revision++;
            }
            car.Occupants.Clear(); car.Trip = false; car.Velocity = 0; car.Pending = true; car.Revision++;
            car.AwaitingBay = false;
            foreach (var bay in parkingBays.Where(b => b.CarId == car.Id)) bay.CarId = -1;
            car.CurrentBay = car.TargetBay = -1;
            foreach (var node in reservations.Where(p => p.Value.Car == car.Id).Select(p => p.Key).ToArray()) reservations.Remove(node);
        }
    }

    private void PrepareSocietyPopulation()
    {
        foreach (var car in cars.Take(traffic).Where(c => c.Pending))
        {
            var bay = parkingBays.FirstOrDefault(b => b.CarId < 0 &&
                cars.Take(traffic).Where(c => c != car && !c.Pending).All(c => !VehicleFootprintsOverlap(b.Position, b.Yaw, c.Position, c.Yaw, car.Kind, c.Kind)) &&
                neighbors.Take(population).Where(n => !n.VehicleId.HasValue).All(n => n.Position.Distance(b.Position) > 3));
            if (bay is null) continue;
            bay.CarId = car.Id; car.CurrentBay = bay.Id; car.TargetBay = -1;
            car.Position = bay.Position; car.Yaw = bay.Yaw; car.Distance = 0;
            car.Velocity = car.StopTime = car.ParkOffset = 0; car.Trip = car.AwaitingBay = false;
            car.Passed.Clear(); car.Pending = false; car.Parking = true; car.Revision++;
            car.Route = new Route(); car.Route.Add(bay.Position); car.Route.Add(bay.Position + bay.Direction);
        }
        foreach (var n in neighbors.Skip(lastPopulation).Take(Math.Max(0, population - lastPopulation)).Where(n => n.Crossing))
        {
            if (!cars.Take(traffic).Where(c => !c.Pending).Any(c => InsideVehicle(n.Position, c))) continue;
            var corner = walks.Skip(n.Node / 4 * 4).Take(4).First(w => cars.Take(traffic).Where(c => !c.Pending).All(c => !InsideVehicle(w.Position, c)));
            n.Node = corner.Id; n.Position = corner.Position; n.Crossing = n.Walking = false;
            n.Path.Clear(); n.GoalNode = -1; n.Revision++;
        }
        lastPopulation = population; lastTraffic = traffic;
    }

    private void PlanTrip(Car car, Point destination)
    {
        car.TripX = destination.X; car.TripZ = destination.Z;
        var bay = parkingBays.Where(b => b.CarId < 0 && cars.Take(traffic).Where(c => c != car && !c.Pending).All(c => !VehicleFootprintsOverlap(b.Position, b.Yaw, c.Position, c.Yaw, car.Kind, c.Kind)))
            .MinBy(b => b.Position.Distance(destination));
        if (bay is null) { if (!car.AwaitingBay) car.AwaitingSince = elapsed; car.AwaitingBay = true; car.Trip = false; return; }
        var heading = new Point(Math.Sin(car.Yaw), Math.Cos(car.Yaw));
        var start = car.CurrentBay >= 0 ? parkingBays[car.CurrentBay].LaneId :
            lanes.Where(l => l.Direction.X * heading.X + l.Direction.Z * heading.Z > .8)
                .MinBy(l => LaneDistance(l, car.Position))!.Id;
        var lanePath = FindLanePath(start, bay.LaneId);
        // A same-lane bay behind the car requires a legal circuit, not a reverse teleport.
        if (lanePath.Count < 2) { car.AwaitingBay = true; car.Trip = false; return; }
        bay.CarId = car.Id; car.TargetBay = bay.Id; car.AwaitingBay = false;
        car.AwaitingSince = -1;
        var ids = lanePath.Skip(1).Select(id => lanes[id].From).Append(lanes[lanePath[^1]].To).ToList();
        var route = new Route(); route.Add(car.Position);
        var startDirection = lanes[start].Direction;
        var reverse = 0.0;
        foreach (var other in NearbyCars(car.Position, 8).Where(c => c != car))
        {
            var offset = other.Position - car.Position;
            var ahead = offset.X * startDirection.X + offset.Z * startDirection.Z;
            var lateral = Math.Abs(offset.X * startDirection.Z - offset.Z * startDirection.X);
            if (ahead > 0 && lateral < 2 && ahead < 6) reverse = .8;
        }
        foreach (var other in NearbyCars(car.Position, 8).Where(c => c != car))
        {
            var hull = VehicleHull(car.Position, car.Yaw, car.Kind); var otherHull = VehicleHull(other.Position, other.Yaw, other.Kind);
            var delta = hull.Center - otherHull.Center;
            var behind = delta.X * startDirection.X + delta.Z * startDirection.Z;
            var lateral = Math.Abs(delta.X * startDirection.Z - delta.Z * startDirection.X);
            if (behind > 0 && lateral < 2) reverse = Math.Min(reverse, Math.Max(0, behind - hull.Length - otherHull.Length - .15));
        }
        var departure = car.Position - startDirection * reverse;
        if (reverse > .01) route.Add(departure, car.Yaw);
        var laneEntry = car.Position - new Point(-startDirection.Z, startDirection.X) * 4.95 + startDirection * 4;
        AddCurve(route, departure, departure + startDirection * .9, laneEntry - startDirection * 3.5, laneEntry);
        car.DepartureEnd = route.Length;
        car.ParkingStart = double.MaxValue; car.ManeuverUntil = 0; car.ManeuverRetry = 0;
        var prior = car.Position - heading * 12;
        for (var i = 0; i < ids.Count - 1; i++)
        {
            var intersection = streets[ids[i]].Position;
            var after = streets[ids[i + 1]].Position;
            var incoming = i == 0 ? startDirection : (intersection - prior).Normalized;
            var outgoing = (after - intersection).Normalized;
            var before = intersection + new Point(-incoming.Z, incoming.X) * 1.65 - incoming * 4.4;
            if ((before - car.Position).X * heading.X + (before - car.Position).Z * heading.Z > 0 || i > 0) route.Add(before);
            route.Stops.Add(new(ids[i], route.Length + 4));
            var exit = intersection + new Point(-outgoing.Z, outgoing.X) * 1.65 + outgoing * 4.4;
            var c1 = before + incoming * 4; var c2 = exit - outgoing * 4;
            for (var k = 1; k <= 20; k++)
            {
                var t = k / 20.0; var u = 1 - t;
                route.Add(before * (u * u * u) + c1 * (3 * u * u * t) + c2 * (3 * u * t * t) + exit * (t * t * t));
            }
            // End in a clear mid-block bay, not inside the next junction's conflict box.
            if (i == ids.Count - 2)
            {
                var parkStart = bay.Position - new Point(-outgoing.Z, outgoing.X) * 4.95 - outgoing * 4;
                route.Add(parkStart);
                car.ParkingStart = route.Length;
                var behind = parkingBays.Any(b => b.LaneId == bay.LaneId &&
                    (bay.Position - b.Position).X * outgoing.X + (bay.Position - b.Position).Z * outgoing.Z is > 0 and < 5.8);
                var inFront = parkingBays.Any(b => b.LaneId == bay.LaneId &&
                    (b.Position - bay.Position).X * outgoing.X + (b.Position - bay.Position).Z * outgoing.Z is > 0 and < 5.8);
                var finish = bay.Position + outgoing * (behind ? inFront ? 0 : .6 : -.1);
                AddCurve(route, parkStart, parkStart + outgoing * 3.5, finish - outgoing * .9, finish);
                route.Add(bay.Position, bay.Yaw);
            }
            else route.Add(after + new Point(-outgoing.Z, outgoing.X) * 1.65 - outgoing * 4.4);
            prior = intersection;
        }
        car.Route = route; car.Distance = car.StopTime = car.ParkOffset = 0;
        car.Passed.Clear(); car.Trip = route.Length > .1;
        car.DestinationNode = lanes[bay.LaneId].To;
        car.Status = "Driving to a chosen destination";
    }

    private static void AddCurve(Route route, Point a, Point b, Point c, Point d)
    {
        for (var k = 1; k <= 32; k++)
        {
            var t = k / 32.0; var u = 1 - t;
            route.Add(a * (u * u * u) + b * (3 * u * u * t) + c * (3 * u * t * t) + d * (t * t * t));
        }
    }

    private Point VehicleDoorStand(Car car)
    {
        var outward = new Point(-Math.Cos(car.Yaw), Math.Sin(car.Yaw));
        return car.Position - outward * 1.7;
    }

    private static (Point Center, Point Forward, Point Side, double Length, double Width) VehicleHull(Point position, double yaw, string kind)
    {
        var forward = new Point(Math.Sin(yaw), Math.Cos(yaw)); var side = new Point(forward.Z, -forward.X);
        var shift = kind == "delivery" ? -.35 : kind == "fire" ? -.25 : 0;
        return (position + forward * shift, forward, side, kind == "delivery" ? 2.5 : kind == "fire" ? 2.4 : kind == "bicycle" ? 1.1 : 2.25, kind == "bicycle" ? .6 : 1.18);
    }

    private static bool InsideVehicle(Point point, Car car) => PointInsideVehicle(point, car.Position, car.Yaw, car.Kind);
    private static double VehicleClearance(Point point, Car car)
    {
        var hull = VehicleHull(car.Position, car.Yaw, car.Kind); var delta = point - hull.Center;
        return Math.Max(Math.Abs(delta.X * hull.Forward.X + delta.Z * hull.Forward.Z) - hull.Length,
            Math.Abs(delta.X * hull.Side.X + delta.Z * hull.Side.Z) - hull.Width);
    }
    private static bool PointInsideVehicle(Point point, Point position, double yaw, string kind)
    {
        var hull = VehicleHull(position, yaw, kind); var delta = point - hull.Center;
        return Math.Abs(delta.X * hull.Forward.X + delta.Z * hull.Forward.Z) < hull.Length + .15 &&
            Math.Abs(delta.X * hull.Side.X + delta.Z * hull.Side.Z) < hull.Width + .15;
    }

    private static bool VehicleFootprintsOverlap(Point a, double yawA, Point b, double yawB, string kindA = "sedan", string kindB = "sedan")
    {
        var hullA = VehicleHull(a, yawA, kindA); var hullB = VehicleHull(b, yawB, kindB);
        var delta = hullB.Center - hullA.Center;
        static double Dot(Point p, Point q) => p.X * q.X + p.Z * q.Z;
        foreach (var axis in new[] { hullA.Forward, hullA.Side, hullB.Forward, hullB.Side })
        {
            var extentA = hullA.Length * Math.Abs(Dot(hullA.Forward, axis)) + hullA.Width * Math.Abs(Dot(hullA.Side, axis));
            var extentB = hullB.Length * Math.Abs(Dot(hullB.Forward, axis)) + hullB.Width * Math.Abs(Dot(hullB.Side, axis));
            if (Math.Abs(Dot(delta, axis)) >= extentA + extentB + .05) return false;
        }
        return true;
    }

    /// <summary>IDM: desired speed, personality headway, relative velocity and net bumper gap.</summary>
    private double DriverVelocity(Car car, double desired, double dt)
    {
        if (desired < .02) return Math.Max(0, car.Velocity - 5.5 * dt);
        var traits = intelligence!.Residents[car.OwnerId].Personality;
        var acceleration = 1.4 + traits.RiskTolerance;
        var headway = .8 + traits.Patience * .8 + traits.Conscientiousness * .3;
        var term = 0.0;
        foreach (var other in NearbyCars(car.Position, 18))
        {
            if (other == car) continue;
            var offset = other.Position - car.Position;
            var ahead = offset.X * Math.Sin(car.Yaw) + offset.Z * Math.Cos(car.Yaw);
            var lateral = Math.Abs(offset.X * Math.Cos(car.Yaw) - offset.Z * Math.Sin(car.Yaw));
            if (ahead <= 0 || lateral >= 1.6 || Math.Cos(other.Yaw - car.Yaw) < .5) continue;
            var gap = Math.Max(.05, ahead - 4.1);
            var wanted = .6 + Math.Max(0, car.Velocity * headway + car.Velocity * (car.Velocity - other.Velocity) / (2 * Math.Sqrt(acceleration * 2.5)));
            term = Math.Max(term, Math.Pow(wanted / gap, 2));
        }
        var change = acceleration * (1 - Math.Pow(car.Velocity / Math.Max(.1, desired), 4) - term);
        return Math.Clamp(car.Velocity + Math.Clamp(change, -5.5, acceleration) * dt, 0, car.Cruise);
    }

    private void RebuildSpatialIndex()
    {
        // Cells limit nearby candidates; right-of-way and exact footprint checks still decide clearance.
        foreach (var items in carCells.Values) items.Clear();
        foreach (var items in residentCells.Values) items.Clear();
        foreach (var c in cars.Take(traffic).Where(c => !c.Pending)) AddCell(carCells, c.Position, c);
        foreach (var n in neighbors.Take(population).Where(n => !n.VehicleId.HasValue && n.VisitStage != "inside")) AddCell(residentCells, n.Position, n);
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

    public sealed record DebugLine(double X1, double Z1, double X2, double Z2, string Color, string Label);
    public sealed record DebugMarker(double X, double Z, double Radius, string Color, string Label);
    public sealed record DebugView(string Mode, DebugLine[] Lines, DebugMarker[] Markers);
    private DebugView? MakeDebugView()
    {
        if (debugMode == "none") return null;
        var lines = new List<DebugLine>(); var markers = new List<DebugMarker>();
        if (debugMode == "navigation")
        {
            foreach (var node in walks) foreach (var next in node.Edges.Where(id => id > node.Id))
                lines.Add(new(node.Position.X, node.Position.Z, walks[next].Position.X, walks[next].Position.Z, "#6fe2c2", ""));
            foreach (var lane in lanes)
            {
                var side = new Point(-lane.Direction.Z, lane.Direction.X) * 1.65;
                var start = streets[lane.From].Position + side + lane.Direction * 4.4;
                var end = streets[lane.To].Position + side - lane.Direction * 4.4;
                lines.Add(new(start.X, start.Z, end.X, end.Z, "#eec16c", $"Directed lane {lane.From} -> {lane.To}"));
                var tip = (start + end) * .5; var tail = tip - lane.Direction * 1.5;
                foreach (var sign in new[] { -1, 1 })
                {
                    var wing = tail + side.Normalized * (sign * .6);
                    lines.Add(new(wing.X, wing.Z, tip.X, tip.Z, "#eec16c", ""));
                }
            }
        }
        if (debugMode == "traffic")
            foreach (var c in cars.Take(traffic).Where(c => !c.Pending))
            {
                var end = c.Route.At(Math.Min(c.Route.Length, c.Distance + 8)).Position;
                lines.Add(new(c.Position.X, c.Position.Z, end.X, end.Z, c.Velocity < .1 ? "#f07868" : "#79dfb1", c.Status));
            }
        if (debugMode is "intentions" or "perception")
            foreach (var n in neighbors.Take(population))
            {
                var intent = intelligence!.GetCurrentIntent(n.Id);
                if (debugMode == "intentions") lines.Add(new(n.Position.X, n.Position.Z, intent.DestinationX, intent.DestinationZ, "#ead27d", intent.Activity));
                else if (debugMode == "perception" && intelligence!.GetPerceptionRange(n.Id) > 0)
                    markers.Add(new(n.Position.X, n.Position.Z, intelligence.GetPerceptionRange(n.Id), "#74c9cb", n.Name));
            }
        if (debugMode is "social" or "events")
        {
            var network = intelligence!.Debug(debugMode == "social" ? "social" : "propagation");
            foreach (var link in network.Links.Where(l => l.FromId >= 0 && l.FromId < population && l.ToId >= 0 && l.ToId < population))
            {
                var a = neighbors[link.FromId]; var b = neighbors[link.ToId];
                lines.Add(new(a.Position.X, a.Position.Z, b.Position.X, b.Position.Z,
                    debugMode == "events" ? "#efa66c" : link.Strength < 0 ? "#d28f81" : "#d999d5", $"{a.Name} -> {b.Name}: {link.Kind}"));
            }
        }
        if (debugMode == "occupancy") foreach (var group in intelligence!.Affordances.GroupBy(a => a.PlaceId))
        {
            var a = group.First(); var capacity = group.Sum(v => v.Capacity); var occupancy = group.Sum(v => v.Occupancy);
            markers.Add(new(a.X, a.Z, .8 + 2 * occupancy / Math.Max(1.0, capacity), group.Any(v => v.Available) ? "#7bddaa" : "#dc8c73", $"{a.Name}: {occupancy}/{capacity}"));
        }
        if (debugMode == "events") foreach (var e in intelligence!.Events.Where(e => !e.Resolved && e.Expires > elapsed))
            markers.Add(new(e.X, e.Z, 1 + Math.Min(8, e.KnownBy * .1), "#e9a864", e.Title));
        return new(debugMode, lines.ToArray(), markers.ToArray());
    }

    public sealed record TrainPose(double X, double Velocity, bool Visible, string State);
    private TrainPose TrainState()
    {
        var pose = TrainSchedule.Sample(elapsed);
        return new(pose.X, pose.Velocity, pose.Visible, pose.State.ToString());
    }
}
