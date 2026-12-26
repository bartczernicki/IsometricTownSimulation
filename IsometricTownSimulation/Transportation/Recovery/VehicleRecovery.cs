using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Housing;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Layouts;
using IsometricTownSimulation.Residents;
using IsometricTownSimulation.Services.Fuel;
using IsometricTownSimulation.Transportation.Parking;
using IsometricTownSimulation.Transportation.Roads;
using IsometricTownSimulation.Transportation.Vehicles;
using static IsometricTownSimulation.TownSimulation;

namespace IsometricTownSimulation.Transportation.Recovery;

/// <summary>
/// Dispatches the tow truck, manages workshop repairs, and reunites drivers with their vehicles.
/// </summary>
internal sealed class VehicleRecovery(TownSimulation town)
{
    // The first delivery truck has a boom instead of a cargo box. Its hull,
    // resident owner, vehicle id and place in the traffic limit stay stable.
    internal const int Wrecker = 3;
    internal const double TowGap = 6.2, RepairDuration = 5 / TownHoursPerSecond;
    private readonly Dictionary<int, Recovery> repairs = [];

    internal IReadOnlyDictionary<int, Recovery> Repairs => repairs;
    internal void RegisterRepair(Recovery job) => repairs.Add(job.Motor.Id, job);
    internal Recovery? Dispatch { get; set; }

    internal RecoveryPose[] WorkshopSnapshot() => repairs.Count == 0 ? [] : repairs.Values.Select(job =>
        new RecoveryPose(job.Motor.Id, Wrecker, job.Slot, job.Z, job.Stage.ToString(), job.Door,
            job.Stage == RecoveryStage.Repair ? Math.Clamp((town.Elapsed - job.Since) / RepairDuration, 0, 1) :
            job.Stage >= RecoveryStage.Ready ? 1 : job.Stage == RecoveryStage.Hitching ? Math.Min(1, (town.Elapsed - job.Since) / 4) : 0)).ToArray();

    /// <summary>Describes the current recovery stage and estimates the time remaining at the workshop.</summary>
    /// <param name="job">Recovery whose stage, bay, and start time determine the message.</param>
    /// <returns>A status line with remaining town minutes while the vehicle is under repair.</returns>
    internal string RepairTitle(Recovery job) => job.Stage switch
    {
        RecoveryStage.Inspect => "A motor stalls · checking under the hood",
        RecoveryStage.Waiting => "Waiting for Miller’s tow truck",
        RecoveryStage.Responding => "Miller’s tow truck is on its way",
        RecoveryStage.Hitching => "Hooking up the stalled car",
        RecoveryStage.Towing => "Towing the car to Miller’s",
        RecoveryStage.Repair => $"Miller’s · bay {job.Slot + 1} · {Math.Max(1, Math.Ceiling((RepairDuration - (town.Elapsed - job.Since)) * TownHoursPerSecond * 60))} town minutes left",
        RecoveryStage.Ready => "Repaired · owner walking back to Miller’s",
        _ => "Leaving Miller’s with the repaired car"
    };

    internal bool WreckerAvailable => town.Traffic > Wrecker && town.Cars[Wrecker] is { Pending: false } truck &&
        truck.OwnerId >= 0 && truck.OwnerId < town.Population;

    /// <summary>Identifies residents whose workshop responsibilities take precedence over ordinary trips.</summary>
    /// <param name="id">The resident ID to check.</param>
    /// <returns><see langword="true"/> for the available wrecker's operator or the owner of a vehicle in the repair queue.</returns>
    internal bool IsRecoveryDuty(int id) => id == town.Cars[Wrecker].OwnerId && WreckerAvailable ||
        repairs.Count != 0 && town.Brain.Residents[id].VehicleId is int car && repairs.ContainsKey(car);

    internal bool WorkshopAvailable => repairs.Count < 2 && WreckerAvailable;
    internal bool HasRepair(int carId) => repairs.ContainsKey(carId);

    internal static readonly Point TowStand = new(26.15, 34.7);

    /// <summary>Places the available operator on standby at the tow stand and sets the truck's response speed.</summary>
    internal void PrepareWrecker()
    {
        if (!WreckerAvailable) return;
        var truck = town.Cars[Wrecker];
        var driver = town.Residents[truck.OwnerId];
        if (driver.VehicleId == Wrecker || driver.Position == TowStand) return;
        town.Homes.EndStay(town.Brain, driver.Id);
        Homes.ResetJourney(driver);
        driver.VisitStage = "";
        driver.Crossing = false;
        driver.Position = TowStand;
        driver.Node = town.WalkDetours.NearestWalkNode(TowStand);
        truck.Cruise = 4.15;
        truck.Status = "Miller’s wrecker · on call";
    }

    /// <summary>
    /// Checks that a straight stretch of road leaves room for inspection, reversing the truck into position,
    /// and towing without obstructing another recovery.
    /// </summary>
    /// <param name="motor">The moving vehicle considered for a breakdown.</param>
    /// <returns><see langword="true"/> if the vehicle is on a suitable lane and the roadside recovery checks pass.</returns>
    internal bool CanRecover(Car motor)
    {
        if (town.RoadTraffic.QueueApproach(motor.Id) is not { } a) return false;
        var lane = town.Parking.Lanes[a.Lane];
        if (a.Along < 9.2 || lane.Length - a.Along < 15.1 ||
            lane.Id == town.Parking.Bays[town.Parking.TowBase].LaneId || lane.From == 11 && lane.To == 15 ||
            !town.Parking.LaneSuccessors[lane.Id].Any(next => next.Direction == lane.Direction)) return false;
        // Both bays can repair cars at once, but only one truck can clear
        // the road. Defer a new random breakdown until the first drop-off.
        if (repairs.Values.Any(r => r.Stage <= RecoveryStage.Towing)) return false;
        // Leave the truck a clear route back to its stand.
        var truck = town.Cars[Wrecker];
        if (truck.Trip && Maneuvers.CorridorHits(truck, truck.Distance, truck.Route.Length, motor.Position, motor.Yaw, motor.Kind))
            return false;
        // Check the same curb strip that TryInspect reserves. Avoid stops beside
        // parked vehicles where the driver would have nowhere to get out.
        var door = motor.Position + new Point(-lane.Direction.Z, lane.Direction.X) * 1.64 - lane.Direction * .42;
        return town.Events.Breakdowns.InspectionClear(motor, door, lane.Direction);
    }

    /// <summary>
    /// Registers eligible breakdowns in the two repair bays, advances the jobs and
    /// moves each garage door according to the approaching truck, car or owner.
    /// </summary>
    /// <param name="brain">The decision system providing breakdown events and tracking driver duties.</param>
    internal void UpdateWorkshop(IntelligenceWorld brain)
    {
        if (!WreckerAvailable) return;
        var truck = town.Cars[Wrecker];
        if (town.ClockHour is >= 10 and < 16 && Dispatch is null && !truck.Trip &&
            truck.CurrentBay == town.Parking.TowBase && brain.Routines(truck.OwnerId)[RoutineKind.Standby] == null)
        {
            brain.BreakChoice(truck.OwnerId, true);
        }
        foreach (var e in brain.Events)
        {
            if (e is not { Kind: "breakdown", Resolved: false, TargetId: int id } ||
                repairs.ContainsKey(id) || repairs.Count >= 2 || town.RoadTraffic.QueueApproach(id) is not { } a) continue;
            var lane = town.Parking.Lanes[a.Lane];
            if (town.Parking.LaneSuccessors[lane.Id].FirstOrDefault(next => next.Direction == lane.Direction) is not { } nextLane) continue;
            var motor = town.Cars[id];
            var slot = repairs.Values.Any(j => j.Slot == 0) ? 1 : 0;
            RegisterRepair(new(motor, e, slot, lane, nextLane) { Since = town.Elapsed });
            if (motor.TargetBay >= 0) town.Parking.Bays[motor.TargetBay].CarId = -1;
            motor.TargetBay = -1;
            motor.Velocity = 0;
            motor.Broken = true;
            motor.Passed.Clear();
        }

        if (repairs.Count == 0) return;
        foreach (var job in repairs.Values)
        {
            var motor = job.Motor;
            var age = town.Elapsed - job.Since;
            switch (job.Stage)
            {
                case RecoveryStage.Inspect:
                    if (!town.Events.IsInspecting(motor.OwnerId)) town.Events.Breakdowns.TryInspect(motor);
                    break;
                case RecoveryStage.Waiting when Dispatch is null && !truck.Trip && truck.CurrentBay == town.Parking.TowBase:
                    DispatchTruck(job, truck);
                    break;
                case RecoveryStage.Hitching when age >= 4:
                    HaulToGarage(job, truck);
                    break;
                case RecoveryStage.Repair when age + 1e-8 >= RepairDuration:
                    // Only elapsed fixed steps count. A held clock works at
                    // night too, while a paused slider edit spends no time.
                    job.Stage = RecoveryStage.Ready;
                    job.Since = town.Elapsed;
                    motor.Broken = false;
                    AssignWalk(job, new(33, 33.4), "Walking back to collect the car at Miller’s");
                    break;
                case RecoveryStage.Departing when motor.Position.X > 42.4 && job.Door <= 0:
                    brain.CompleteGarageRepair(job.Call, motor.OwnerId, FuelService.Mechanic);
                    brain.ReleaseDuty(motor.OwnerId, job, DecisionOutcome.Completed, "Collected the repaired car and left the garage.");
                    repairs.Remove(motor.Id);
                    continue;
            }
            var open = job.Stage == RecoveryStage.Towing && truck.Position.Distance(new(27, job.Z)) < 15 ||
                job.Stage == RecoveryStage.Repair && (age < 3 || truck.Position.Distance(new(39, job.Z)) < 5) ||
                job.Stage == RecoveryStage.Ready && town.Residents[motor.OwnerId].Position.Distance(new(33, 33.4)) < 6 ||
                job.Stage == RecoveryStage.Departing && motor.Position.X <= 42.4;
            job.Door = Approach(job.Door, open ? 1 : 0, FixedStep / 1.45);
            if (job.Stage != RecoveryStage.Departing) motor.Status = RepairTitle(job);
        }
    }

    /// <summary>Assigns the owner a walking leg tied to the active breakdown event.</summary>
    /// <param name="job">The repair that owns the driver's recovery duty.</param>
    /// <param name="goal">The original destination or the garage collection point.</param>
    /// <param name="description">The explanation shown for this part of the journey.</param>
    private void AssignWalk(Recovery job, Point goal, string description)
    {
        var n = town.Residents[job.Motor.OwnerId];
        town.Brain.Assign(n.Id, new("recovery", description, goal.X, goal.Z, true, false, false,
            null, null, null, "", town.Elapsed + 600, []), job, DecisionType.ReactiveDecision,
            new("Vehicle recovery", "Leave the stalled car for repair and collect it at Miller’s.",
                EventId: job.Call.Id, Eligibility: "Owner of the stalled car"));
    }

    /// <summary>
    /// Ends the stalled trip after inspection, queues the tow and sends the owner
    /// toward the original destination on foot, using the near curb when possible.
    /// </summary>
    /// <param name="carId">The stalled vehicle's ID in the active repair queue.</param>
    /// <param name="n">The driver who has finished inspecting the vehicle.</param>
    internal void ReleaseDriver(int carId, Resident n)
    {
        var job = repairs[carId];
        Homes.ResetJourney(n);
        n.Node = town.WalkDetours.NearestWalkNode(n.Position);
        // From the hood the nearest graph node can be diagonally across the
        // stalled car. Step onto this lane's sidewalk before routing on foot.
        var outward = new Point(-job.Lane.Direction.Z, job.Lane.Direction.X);
        var fromCenter = n.Position - town.Streets[job.Lane.From].Position;
        var across = fromCenter.Dot(outward);
        var curb = n.Position + outward * (TownLayout.SidewalkOffset - across);
        if (town.Courtesy.OnRoad(n.Position) && across > 0)
        {
            // A lamp can block the direct step off the road even with a
            // clear path to the hood. Detours normally start on pavement.
            foreach (var offset in new[] { 0, -1, 1, -2, 2 })
            {
                var refuge = curb + job.Lane.Direction * offset;
                if (town.Courtesy.OnRoad(refuge) || !town.SceneGeometry.WalkingPathClear(n.Position, refuge) ||
                    !WalkDetours.WalkingBodyClear(n.Position, refuge, town.Society.NearbyCars(refuge, 7))) continue;
                n.CourtesyPoint = refuge;
                n.CourtesyUntil = town.Elapsed;
                break;
            }
        }
        job.Stage = RecoveryStage.Waiting;
        job.Motor.Trip = false;
        AssignWalk(job, job.Destination, "Continuing on foot while Miller’s repairs the motor");
    }

    /// <summary>
    /// Handles collection at the garage, including waiting for the door to open
    /// and a usable route to a parking space near the original destination.
    /// </summary>
    /// <param name="n">The resident who may be collecting a repaired car.</param>
    /// <param name="dt">Simulation seconds to add to the time spent boarding.</param>
    /// <returns><see langword="true"/> if collection handles this step, including time spent waiting for a departure route.</returns>
    internal bool CollectMotor(Resident n, double dt)
    {
        if (repairs.Count == 0 || n.VehicleId.HasValue || town.Brain.Residents[n.Id].VehicleId is not int id ||
            !repairs.TryGetValue(id, out var job) || job.Stage != RecoveryStage.Ready ||
            n.Position.Distance(new(33, 33.4)) > .45 || n.Path.Count != 0) return false;
        n.State = "Collecting the keys at Miller’s";
        var motor = job.Motor;
        motor.Boarding += dt;
        if (motor.Boarding < 2 || job.Door < 1) return true;
        // A second fault may have closed the nearest destination lane. Try
        // the next usable space instead of holding the first car at the desk.
        if (town.Elapsed < motor.RetryAt) return true;
        var exit = GarageExit;
        var bay = FindReturnBay(job, exit);
        if (bay is null || ServicePath(exit, town.Parking.Lanes[bay.LaneId]) is not { } path)
        {
            motor.RetryAt = town.Elapsed + 1;
            return true;
        }
        motor.Boarding = 0;
        motor.Occupants.Add(n.Id);
        n.VehicleId = id;
        n.Position = motor.Position;
        Homes.ResetJourney(n);
        job.Stage = RecoveryStage.Departing;
        town.Society.FollowLanes(motor, path, bay, null, fromGarage: true);
        return true;
    }

    private Lane GarageExit => town.Parking.Lanes.First(l => l.From == 11 && l.To == 15);

    // CollectMotor runs for every resident. Only prepare the parking search
    // when an owner has finished boarding and can actually leave the garage.
    private ParkingBay? FindReturnBay(Recovery job, Lane exit) =>
        town.Parking.Bays.Where(b => b.CarId < 0 && town.Parking.CanUseBay(job.Motor, b) &&
            b.LaneId != exit.Id && !BlocksLane(b.LaneId)).MinBy(b => b.Position.Distance(job.Destination));

    /// <summary>A disabled vehicle blocks its lane until the wrecker starts towing it.</summary>
    internal bool BlocksLane(int laneId)
    {
        foreach (var job in repairs.Values)
            if (job.BlocksTraffic && job.Lane.Id == laneId) return true;
        return false;
    }

    /// <summary>
    /// Searches for legal turns around vehicles awaiting pickup using breadth-first search.
    /// Recomputes the route between recovery legs so a cached path cannot lead back into the queue.
    /// </summary>
    /// <param name="start">The lane where the vehicle starts.</param>
    /// <param name="goal">The destination lane to reach.</param>
    /// <param name="avoidSecondSignal"><see langword="true"/> to exclude subsequent lanes that lead to traffic lights.</param>
    /// <param name="blockedLane">An additional lane ID to avoid entering, or -1 for no extra restriction.</param>
    /// <returns>A path with the fewest lane transitions, including both endpoints, or <see langword="null"/> if none exists.</returns>
    internal int[]? ServicePath(Lane start, Lane goal, bool avoidSecondSignal = false, int blockedLane = -1)
    {
        var prior = new int[town.Parking.Lanes.Count];
        Array.Fill(prior, -1);
        var pending = new Queue<Lane>();
        pending.Enqueue(start);
        prior[start.Id] = start.Id;
        while (pending.TryDequeue(out var current))
        {
            if (current == goal)
            {
                var path = new List<int>();
                for (var id = goal.Id; id != start.Id; id = prior[id]) path.Add(id);
                path.Add(start.Id);
                path.Reverse();
                return path.ToArray();
            }
            foreach (var next in town.Parking.LaneSuccessors[current.Id])
            {
                if (next.Id == blockedLane) continue;
                if (avoidSecondSignal && TownLayout.HasSignal(next.To)) continue;
                if (prior[next.Id] != -1 || BlocksLane(next.Id)) continue;
                prior[next.Id] = current.Id;
                pending.Enqueue(next);
            }
        }
        return null;
    }

    /// <summary>
    /// Routes the wrecker beyond the stalled car and adds a reversing approach
    /// to the hitch point. The job stays queued if no approach is available.
    /// </summary>
    /// <param name="job">The waiting call selected for pickup.</param>
    /// <param name="truck">The unoccupied wrecker at its stand.</param>
    private void DispatchTruck(Recovery job, Car truck)
    {
        var stand = town.Parking.Bays[town.Parking.TowBase];
        var path = ServicePath(town.Parking.Lanes[stand.LaneId], job.Continuation);
        if (path is not { Length: > 1 }) return;
        // The stand already feeds into a light. Prefer a short loop around
        // downtown over waiting through two consecutive signal cycles.
        if (TownLayout.HasSignal(town.Parking.Lanes[path[1]].To) &&
            ServicePath(town.Parking.Lanes[stand.LaneId], job.Continuation, avoidSecondSignal: true) is { } bypass &&
            bypass.Length <= path.Length + 4)
            path = bypass;
        Dispatch = job;
        job.Stage = RecoveryStage.Responding;
        var driver = town.Residents[truck.OwnerId];
        truck.Occupants.Add(driver.Id);
        driver.VehicleId = truck.Id;
        driver.Position = truck.Position;
        truck.Parking = false;
        town.Society.FollowLanes(truck, path, null, stand, (route, heading) =>
        {
            // The last turn and the entire reversing move use one exclusive
            // reservation. The original car remains a real stationary obstacle.
            route.Add(job.Motor.Position + heading * TowGap, job.Motor.Yaw);
        });
    }

    /// <summary>
    /// Starts the tow when a legal path back is available and extends the route
    /// through the assigned workshop bay.
    /// </summary>
    /// <param name="job">The hitched vehicle and its workshop assignment.</param>
    /// <param name="truck">The wrecker at the pickup point.</param>
    private void HaulToGarage(Recovery job, Car truck)
    {
        var path = ServicePath(job.Lane, town.Parking.Lanes[town.Parking.Bays[town.Parking.TowBase].LaneId]);
        if (path == null) return;
        job.Stage = RecoveryStage.Towing;
        truck.Reversing = false;
        truck.StopTime = 0;
        town.Society.FollowLanes(truck, path, null, null, (route, _) =>
        {
            // Both ends of each lane are open. Enter from the west avenue,
            // leave the disabled vehicle behind, then continue out to the east.
            // Straighten the longest truck before its nose reaches the jamb.
            var start = new Point(21.65, job.Z + 4.4);
            route.Add(start);
            Society.AddCurve(route, start, start + new Point(0, -2.4), new(23, job.Z), new(25.2, job.Z));
            route.Add(new(36.5, job.Z));
        });
        job.Tail = -TowGap;
    }

    /// <summary>Appends a curve from a workshop bay onto the street at the east exit.</summary>
    /// <param name="route">The departure route to extend.</param>
    /// <param name="position">The vehicle's starting position, whose Z coordinate selects the bay.</param>
    internal static void AddGarageExit(Route route, Point position)
    {
        var start = new Point(39, position.Z);
        route.Add(start);
        // Hold straight until the rear of the wrecker clears the workshop post.
        Society.AddCurve(route, start, start + new Point(4.3, 0), new(45.35, position.Z + .85), new(45.35, position.Z + 4.5));
    }

    /// <summary>Identifies the last junction of a pickup or tow where clearance extends to the route end.</summary>
    /// <param name="c">The vehicle approaching a junction.</param>
    /// <param name="stop">The stop being considered for admission.</param>
    /// <returns><see langword="true"/> if the wrecker needs one continuous clearance through the final maneuver.</returns>
    internal bool SpecialArrival(Car c, Stop stop) => c.Id == Wrecker &&
        Dispatch is { Stage: RecoveryStage.Towing or RecoveryStage.Responding } && ReferenceEquals(c.Route.Stops[^1], stop);

    /// <summary>Checks whether a towed vehicle still occupies a junction behind the wrecker.</summary>
    /// <param name="id">The ID of the lead vehicle.</param>
    /// <param name="node">The street node ID of the junction.</param>
    /// <returns><see langword="true"/> if the attached vehicle remains within the junction clearance radius.</returns>
    internal bool TailInJunction(int id, int node) => id == Wrecker && Dispatch is { Stage: RecoveryStage.Towing } j &&
        j.Motor.Position.Distance(town.Streets[node].Position) < JunctionRadius;

    /// <summary>
    /// Traces the truck’s path to keep the two vehicle centers a fixed distance apart around bends.
    /// Moves the towed vehicle only after the proposed movement clears both footprints.
    /// </summary>
    /// <param name="truck">The lead vehicle proposing a step.</param>
    /// <param name="distance">The proposed distance along the lead vehicle's route, in meters.</param>
    /// <param name="lead">The proposed position of the lead vehicle.</param>
    /// <param name="yaw">The proposed heading of the lead vehicle in radians.</param>
    /// <returns><see langword="true"/> if no trailer is attached or the trailer moved safely.</returns>
    internal bool TrailerClear(Car truck, double distance, Point lead, double yaw)
    {
        if (truck.Id != Wrecker || Dispatch is not { Stage: RecoveryStage.Towing } job) return true;
        var motor = job.Motor;
        (Point Position, double Yaw) At(double d)
        {
            if (d < 0) return (truck.Route.At(0).Position + job.Lane.Direction * d, Math.Atan2(job.Lane.Direction.X, job.Lane.Direction.Z));
            var sample = truck.Route.At(d);
            return (sample.Position, sample.Yaw);
        }
        double lo = job.Tail, hi = distance;
        for (int k = 0; k < 22; k++)
        {
            var mid = (lo + hi) * .5;
            if (At(mid).Position.Distance(lead) > TowGap) lo = mid;
            else hi = mid;
        }
        var (point, angle) = At(lo);
        var body = Society.VehicleHull(point, angle, motor.Kind);
        if (!ParkingManager.ClearOfBuildings(motor.Position, point, angle, motor.Kind) ||
            !ParkingManager.ClearOfBuildings(truck.Position, lead, yaw, truck.Kind) ||
            Society.VehicleFootprintsOverlap(body, Society.VehicleHull(lead, yaw, truck.Kind)) ||
            town.Society.NearbyCars(point, 8).Any(c => c != truck && c != motor && Society.VehicleFootprintsOverlap(body, Society.VehicleHull(c.Position, c.Yaw, c.Kind))) ||
            town.Events.Breakdowns.ReservedForInspection(motor, body)) return false;
        if (town.Society.NearbyResidents(point, 6).Any(n => Society.PointInsideVehicle(n.Position, body)))
        {
            // The tail follows a different curve from the cab. Let a blocked
            // walker yield to the approaching body at its actual turn angle.
            job.WaitingForWalker = body;
            return false;
        }
        job.Tail = lo;
        motor.Position = point;
        motor.Yaw = angle;
        motor.Velocity = truck.Velocity;
        return true;
    }

    /// <summary>
    /// Handles one movement step for the wrecker or a vehicle under repair,
    /// including pickup, drop-off and return to the tow stand.
    /// </summary>
    /// <param name="c">The vehicle being processed by the traffic update.</param>
    /// <returns>
    /// <see langword="true"/> if recovery handles this step or <see langword="false"/> to continue
    /// with normal driving, including garage departures.
    /// </returns>
    internal bool MoveRecovery(Car c)
    {
        if (c.Id != Wrecker)
        {
            if (!repairs.TryGetValue(c.Id, out var job)) return false;
            if (job.Stage != RecoveryStage.Departing) return true;
            // The incident remains live until the repaired vehicle clears
            // the door. It must already be drivable during this short exit.
            town.Events.Breakdowns.ClearBreakdown(c.Id);
            return false;
        }
        if (Dispatch != null) Dispatch.WaitingForWalker = null;
        if (!c.Trip) return true;
        town.ReleaseClearedJunctions(c);
        if (!town.Maneuvers.AdmitManeuver(c)) { c.Velocity = 0; c.Status = "Waiting for a clear road"; return true; }
        town.MoveCar(c, FixedStep, town.Population);
        var driver = town.Residents[c.OwnerId];
        driver.Position = c.Position;
        driver.Yaw = c.Yaw;
        if (c.CurrentBay >= 0 && c.Distance >= c.DepartureEnd)
        {
            town.Parking.Bays[c.CurrentBay].CarId = -1;
            c.CurrentBay = -1;
        }
        if (Dispatch is { Stage: RecoveryStage.Towing } tow) tow.Motor.Velocity = c.Velocity;
        if (c.Velocity > .05) c.Status = Dispatch is null ? "Returning to Miller’s" : RepairTitle(Dispatch);
        if (c.Trip) return true;
        c.ManeuverUntil = 0;
        c.Passed.Clear();
        c.Reversing = false;
        if (Dispatch is { Stage: RecoveryStage.Responding } pickup)
        {
            pickup.Stage = RecoveryStage.Hitching;
            pickup.Since = town.Elapsed;
            c.Status = RepairTitle(pickup);
        }
        else if (Dispatch is { Stage: RecoveryStage.Towing } drop)
        {
            drop.Motor.Velocity = 0;
            drop.Motor.Parking = true;
            drop.Stage = RecoveryStage.Repair;
            drop.Since = town.Elapsed;
            Dispatch = null;
            var stand = town.Parking.Bays[town.Parking.TowBase];
            town.Society.FollowLanes(c, ServicePath(GarageExit, town.Parking.Lanes[stand.LaneId])!, stand, null, fromGarage: true);
        }
        else
        {
            c.CurrentBay = town.Parking.TowBase;
            c.TargetBay = -1;
            c.Parking = true;
            c.Occupants.Clear();
            driver.VehicleId = null;
            driver.Position = TowStand;
            c.Status = "Miller’s wrecker · on call";
        }
        return true;
    }

    /// <summary>
    /// Cancels affected repairs, frees reservations, and separates owners from vehicles that need
    /// placement after a reload or a change in active counts, even while paused.
    /// </summary>
    /// <param name="reset">Set to <see langword="true"/> to cancel even jobs that can still run.</param>
    internal void RetireRecoveries(bool reset)
    {
        foreach (var job in repairs.Values)
        {
            var c = job.Motor;
            if (!reset && c.Id < town.Traffic && c.OwnerId < town.Population && WreckerAvailable) continue;
            town.Brain.ReleaseDuty(c.OwnerId, job, DecisionOutcome.Interrupted, "Vehicle recovery was cancelled.");
            town.Events.Breakdowns.CancelInspection(c.OwnerId);
            // An import can replace a job even with the driver already in
            // the cab. Break both sides of that association before respawn.
            if (c.Occupants.Remove(c.OwnerId))
            {
                var owner = town.Residents[c.OwnerId];
                owner.VehicleId = null;
                Homes.ResetJourney(owner);
                owner.Node = town.WalkDetours.NearestWalkNode(new(33, 33.4));
                owner.Position = town.Walks[owner.Node].Position;
            }
            c.Broken = false;
            c.Passed.Clear();
            c.Boarding = 0;
            c.Pending = true;
            c.Trip = false;
            if (c.TargetBay >= 0) town.Parking.Bays[c.TargetBay].CarId = -1;
            c.TargetBay = -1;
            if (Dispatch == job)
            {
                Dispatch = null;
                var truck = town.Cars[Wrecker];
                truck.Trip = false;
                truck.Pending = true;
                truck.Passed.Clear();
                truck.CurrentBay = truck.TargetBay = -1;
                truck.Occupants.Clear();
                var operatorOnDuty = town.Residents[truck.OwnerId];
                operatorOnDuty.VehicleId = null;
                operatorOnDuty.Position = TowStand;
                operatorOnDuty.Node = town.WalkDetours.NearestWalkNode(TowStand);
                truck.Status = "Miller’s wrecker · on call";
                town.Parking.Bays[town.Parking.TowBase].CarId = -1;
            }
            repairs.Remove(c.Id);
        }
    }
}
