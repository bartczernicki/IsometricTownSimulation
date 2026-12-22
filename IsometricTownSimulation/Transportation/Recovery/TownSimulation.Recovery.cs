using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Layouts;
using IsometricTownSimulation.Residents;
using IsometricTownSimulation.Transportation.Recovery;
using IsometricTownSimulation.Transportation.Roads;
using IsometricTownSimulation.Transportation.Vehicles;

namespace IsometricTownSimulation;

public sealed partial class TownSimulation
{
    // The first delivery truck has a boom instead of a cargo box. Its hull,
    // resident owner, vehicle id and place in the traffic limit stay stable.
    internal const int Wrecker = 3;
    private const double TowGap = 6.2, RepairDuration = 5 / TownHoursPerSecond;
    private int towBase = -1;
    private readonly Dictionary<int, Recovery> repairs = [];
    private Recovery? dispatch;
    private RecoveryPose[] WorkshopSnapshot() => repairs.Count == 0 ? [] : repairs.Values.Select(job =>
        new RecoveryPose(job.Motor.Id, Wrecker, job.Slot, job.Z, job.Stage.ToString(), job.Door,
            job.Stage == RecoveryStage.Repair ? Math.Clamp((elapsed - job.Since) / RepairDuration, 0, 1) :
            job.Stage >= RecoveryStage.Ready ? 1 : job.Stage == RecoveryStage.Hitching ? Math.Min(1, (elapsed - job.Since) / 4) : 0)).ToArray();

    private string RepairTitle(Recovery job) => job.Stage switch
    {
        RecoveryStage.Inspect => "A motor stalls · checking under the hood",
        RecoveryStage.Waiting => "Waiting for Miller’s tow truck",
        RecoveryStage.Responding => "Miller’s tow truck is on its way",
        RecoveryStage.Hitching => "Hooking up the stalled car",
        RecoveryStage.Towing => "Towing the car to Miller’s",
        RecoveryStage.Repair => $"Miller’s · bay {job.Slot + 1} · {Math.Max(1, Math.Ceiling((RepairDuration - (elapsed - job.Since)) * TownHoursPerSecond * 60))} town minutes left",
        RecoveryStage.Ready => "Repaired · owner walking back to Miller’s",
        _ => "Leaving Miller’s with the repaired car"
    };

    private bool WreckerAvailable => traffic > Wrecker && cars[Wrecker] is { Pending: false } truck &&
        truck.OwnerId >= 0 && truck.OwnerId < population;
    internal bool IsRecoveryDuty(int id) => id == cars[Wrecker].OwnerId && WreckerAvailable ||
        repairs.Count != 0 && intelligence!.Residents[id].VehicleId is int car && repairs.ContainsKey(car);

    internal bool WorkshopAvailable => repairs.Count < 2 && WreckerAvailable;
    internal bool HasRepair(int carId) => repairs.ContainsKey(carId);

    private static readonly Point TowStand = new(26.15, 34.7);
    private void PrepareWrecker()
    {
        if (!WreckerAvailable) return;
        var truck = cars[Wrecker];
        var driver = neighbors[truck.OwnerId];
        if (driver.VehicleId == Wrecker || driver.Position == TowStand) return;
        EndStay(intelligence!, driver.Id);
        ResetJourney(driver);
        driver.VisitStage = "";
        driver.Crossing = false;
        driver.Position = TowStand;
        driver.Node = NearestWalkNode(TowStand);
        truck.Cruise = 4.15;
        truck.Status = "Miller’s wrecker · on call";
    }

    // Only admit a call on a straight, recoverable stretch. A clear road
    // beyond the next crossing lets the truck approach from a side street,
    // then reverse towards the hood without driving through the queue.
    internal bool CanRecover(Car motor)
    {
        if (QueueApproach(motor.Id) is not { } a) return false;
        var lane = lanes[a.Lane];
        if (a.Along < 9.2 || lane.Length - a.Along < 15.1 ||
            lane.Id == parkingBays[towBase].LaneId || lane.From == 11 && lane.To == 15 ||
            !laneSuccessors[lane.Id].Any(next => next.Direction == lane.Direction)) return false;
        // Both bays can repair cars at once, but only one truck can clear
        // the road. Defer a new random breakdown until the first drop-off.
        if (repairs.Values.Any(r => r.Stage <= RecoveryStage.Towing)) return false;
        // Leave the truck a clear route back to its stand.
        var truck = cars[Wrecker];
        if (truck.Trip && CorridorHits(truck, truck.Distance, truck.Route.Length, motor.Position, motor.Yaw, motor.Kind))
            return false;
        // Check the same curb strip that TryInspect reserves. Avoid stops beside
        // parked vehicles where the driver would have nowhere to get out.
        var door = motor.Position + new Point(-lane.Direction.Z, lane.Direction.X) * 1.64 - lane.Direction * .42;
        return breakdowns.InspectionClear(motor, door, lane.Direction);
    }

    private void UpdateWorkshop(IntelligenceWorld brain)
    {
        if (!WreckerAvailable) return;
        foreach (var e in brain.Events)
        {
            if (e is not { Kind: "breakdown", Resolved: false, TargetId: int id } ||
                repairs.ContainsKey(id) || repairs.Count >= 2 || QueueApproach(id) is not { } a) continue;
            var lane = lanes[a.Lane];
            if (laneSuccessors[lane.Id].FirstOrDefault(next => next.Direction == lane.Direction) is not { } nextLane) continue;
            var motor = cars[id];
            var slot = repairs.Values.Any(j => j.Slot == 0) ? 1 : 0;
            repairs.Add(id, new(motor, e, slot, lane, nextLane) { Since = elapsed });
            if (motor.TargetBay >= 0) parkingBays[motor.TargetBay].CarId = -1;
            motor.TargetBay = -1;
            motor.Velocity = 0;
            motor.Broken = true;
            motor.Passed.Clear();
        }

        if (repairs.Count == 0) return;
        var truck = cars[Wrecker];
        foreach (var job in repairs.Values)
        {
            var motor = job.Motor;
            var age = elapsed - job.Since;
            switch (job.Stage)
            {
                case RecoveryStage.Inspect:
                    if (!IsInspecting(motor.OwnerId)) breakdowns.TryInspect(motor);
                    break;
                case RecoveryStage.Waiting when dispatch is null && !truck.Trip && truck.CurrentBay == towBase:
                    DispatchTruck(job, truck);
                    break;
                case RecoveryStage.Hitching when age >= 4:
                    HaulToGarage(job, truck);
                    break;
                case RecoveryStage.Repair when age + 1e-8 >= RepairDuration:
                    // Only elapsed fixed steps count. A held clock works at
                    // night too, while a paused slider edit spends no time.
                    job.Stage = RecoveryStage.Ready;
                    job.Since = elapsed;
                    motor.Broken = false;
                    AssignWalk(job, new(33, 33.4), "Walking back to collect the car at Miller’s");
                    break;
                case RecoveryStage.Departing when motor.Position.X > 42.4 && job.Door <= 0:
                    brain.CompleteGarageRepair(job.Call, motor.OwnerId, Mechanic);
                    brain.ReleaseDuty(motor.OwnerId);
                    repairs.Remove(motor.Id);
                    continue;
            }
            var open = job.Stage == RecoveryStage.Towing && truck.Position.Distance(new(27, job.Z)) < 15 ||
                job.Stage == RecoveryStage.Repair && (age < 3 || truck.Position.Distance(new(39, job.Z)) < 5) ||
                job.Stage == RecoveryStage.Ready && neighbors[motor.OwnerId].Position.Distance(new(33, 33.4)) < 6 ||
                job.Stage == RecoveryStage.Departing && motor.Position.X <= 42.4;
            job.Door = Approach(job.Door, open ? 1 : 0, FixedStep / 1.45);
            if (job.Stage != RecoveryStage.Departing) motor.Status = RepairTitle(job);
        }
    }

    private void AssignWalk(Recovery job, Point goal, string description)
    {
        var n = neighbors[job.Motor.OwnerId];
        intelligence!.Assign(n.Id, new("recovery", description, goal.X, goal.Z, true, false, false,
            null, null, null, "", elapsed + 600, []));
    }

    internal void ReleaseDriver(int carId, Resident n)
    {
        var job = repairs[carId];
        ResetJourney(n);
        n.Node = NearestWalkNode(n.Position);
        // From the hood the nearest graph node can be diagonally across the
        // stalled car. Step onto this lane's sidewalk before routing on foot.
        var outward = new Point(-job.Lane.Direction.Z, job.Lane.Direction.X);
        var fromCenter = n.Position - streets[job.Lane.From].Position;
        var across = fromCenter.X * outward.X + fromCenter.Z * outward.Z;
        var curb = n.Position + outward * (TownLayout.SidewalkOffset - across);
        if (OnRoad(n.Position) && across > 0 && !OnRoad(curb) &&
            WalkingBodyClear(n.Position, curb, NearbyCars(curb, 7)))
        {
            n.CourtesyPoint = curb;
            n.CourtesyUntil = elapsed;
        }
        job.Stage = RecoveryStage.Waiting;
        job.Motor.Trip = false;
        AssignWalk(job, job.Destination, "Continuing on foot while Miller’s repairs the motor");
    }

    private bool CollectMotor(Resident n, double dt)
    {
        if (repairs.Count == 0 || n.VehicleId.HasValue || intelligence!.Residents[n.Id].VehicleId is not int id ||
            !repairs.TryGetValue(id, out var job) || job.Stage != RecoveryStage.Ready ||
            n.Position.Distance(new(33, 33.4)) > .45 || n.Path.Count != 0) return false;
        n.State = "Collecting the keys at Miller’s";
        var motor = job.Motor;
        motor.Boarding += dt;
        if (motor.Boarding < 2 || job.Door < 1) return true;
        // A second fault may have closed the nearest destination lane. Try
        // the next usable space instead of holding the first car at the desk.
        if (elapsed < motor.RetryAt) return true;
        var exit = GarageExit;
        var bay = parkingBays.Where(b => b.CarId < 0 && CanUseBay(motor, b) && b.LaneId != exit.Id &&
            !repairs.Values.Any(r => r.Stage <= RecoveryStage.Hitching && r.Lane.Id == b.LaneId))
            .MinBy(b => b.Position.Distance(job.Destination));
        if (bay is null || ServicePath(exit, lanes[bay.LaneId]) is not { } path)
        {
            motor.RetryAt = elapsed + 1;
            return true;
        }
        motor.Boarding = 0;
        motor.Occupants.Add(n.Id);
        n.VehicleId = id;
        n.Position = motor.Position;
        ResetJourney(n);
        job.Stage = RecoveryStage.Departing;
        FollowLanes(motor, path, bay, null, fromGarage: true);
        return true;
    }

    private Lane GarageExit => lanes.First(l => l.From == 11 && l.To == 15);

    // A rescue cannot reuse a cached A* path through the very queue it must
    // clear. Search only on transitions between legs, never every frame.
    private int[]? ServicePath(Lane start, Lane goal, bool avoidSecondSignal = false)
    {
        var prior = new int[lanes.Count];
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
            foreach (var next in laneSuccessors[current.Id])
            {
                if (avoidSecondSignal && TownLayout.HasSignal(next.To)) continue;
                if (prior[next.Id] != -1 || repairs.Values.Any(j => j.Stage <= RecoveryStage.Hitching && j.Lane == next)) continue;
                prior[next.Id] = current.Id;
                pending.Enqueue(next);
            }
        }
        return null;
    }

    private void DispatchTruck(Recovery job, Car truck)
    {
        var stand = parkingBays[towBase];
        var path = ServicePath(lanes[stand.LaneId], job.Continuation);
        if (path is not { Length: > 1 }) return;
        // The stand already feeds into a light. Prefer a short loop around
        // downtown over waiting through two consecutive signal cycles.
        if (TownLayout.HasSignal(lanes[path[1]].To) &&
            ServicePath(lanes[stand.LaneId], job.Continuation, avoidSecondSignal: true) is { } bypass &&
            bypass.Length <= path.Length + 4)
            path = bypass;
        dispatch = job;
        job.Stage = RecoveryStage.Responding;
        var driver = neighbors[truck.OwnerId];
        truck.Occupants.Add(driver.Id);
        driver.VehicleId = truck.Id;
        driver.Position = truck.Position;
        truck.Parking = false;
        FollowLanes(truck, path, null, stand, (route, heading) =>
        {
            // The last turn and the entire reversing move use one exclusive
            // reservation. The original car remains a real stationary obstacle.
            route.Add(job.Motor.Position + heading * TowGap, job.Motor.Yaw);
        });
    }

    private void HaulToGarage(Recovery job, Car truck)
    {
        var path = ServicePath(job.Lane, lanes[parkingBays[towBase].LaneId]);
        if (path == null) return;
        job.Stage = RecoveryStage.Towing;
        truck.Reversing = false;
        truck.StopTime = 0;
        FollowLanes(truck, path, null, null, (route, _) =>
        {
            // Both ends of each lane are open. Enter from the west avenue,
            // leave the disabled vehicle behind, then continue out to the east.
            // Straighten the longest truck before its nose reaches the jamb.
            var start = new Point(21.65, job.Z + 4.4);
            route.Add(start);
            AddCurve(route, start, start + new Point(0, -2.4), new(23, job.Z), new(25.2, job.Z));
            route.Add(new(36.5, job.Z));
        });
        job.Tail = -TowGap;
    }

    private static void AddGarageExit(Route route, Point position)
    {
        var start = new Point(39, position.Z);
        route.Add(start);
        AddCurve(route, start, start + new Point(3.5, 0), new(45.35, position.Z + 1.3), new(45.35, position.Z + 4.5));
    }

    private bool SpecialArrival(Car c, Stop stop) => c.Id == Wrecker &&
        dispatch is { Stage: RecoveryStage.Towing or RecoveryStage.Responding } && ReferenceEquals(c.Route.Stops[^1], stop);

    private bool TailInJunction(int id, int node) => id == Wrecker && dispatch is { Stage: RecoveryStage.Towing } j &&
        j.Motor.Position.Distance(streets[node].Position) < 9;

    // Follow the actual wheel path. On a bend a fixed arc-length offset would
    // shorten the tow line. Solve for a constant centre-to-centre distance on
    // the preceding path, then admit both vehicle footprints atomically.
    private bool TrailerClear(Car truck, double distance, Point lead, double yaw)
    {
        if (truck.Id != Wrecker || dispatch is not { Stage: RecoveryStage.Towing } job) return true;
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
        var body = VehicleHull(point, angle, motor.Kind);
        if (!ClearOfBuildings(motor.Position, point, angle, motor.Kind) ||
            !ClearOfBuildings(truck.Position, lead, yaw, truck.Kind) ||
            VehicleFootprintsOverlap(body, VehicleHull(lead, yaw, truck.Kind)) ||
            NearbyCars(point, 8).Any(c => c != truck && c != motor && VehicleFootprintsOverlap(body, VehicleHull(c.Position, c.Yaw, c.Kind))) ||
            breakdowns.ReservedForInspection(motor, body)) return false;
        if (NearbyResidents(point, 6).Any(n => PointInsideVehicle(n.Position, body)))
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

    private bool MoveRecovery(Car c)
    {
        if (c.Id != Wrecker)
        {
            if (!repairs.TryGetValue(c.Id, out var job)) return false;
            if (job.Stage != RecoveryStage.Departing) return true;
            // The incident remains live until the repaired vehicle clears
            // the door. It must already be drivable during this short exit.
            breakdowns.ClearBreakdown(c.Id);
            return false;
        }
        if (dispatch != null) dispatch.WaitingForWalker = null;
        if (!c.Trip) return true;
        foreach (var node in c.Passed.Where(id => !OccupiesIntersection(c.Id, id)).ToArray()) c.Passed.Remove(node);
        if (!AdmitManeuver(c)) { c.Velocity = 0; c.Status = "Waiting for a clear road"; return true; }
        MoveCar(c, FixedStep, population);
        var driver = neighbors[c.OwnerId];
        driver.Position = c.Position;
        driver.Yaw = c.Yaw;
        if (c.CurrentBay >= 0 && c.Distance >= c.DepartureEnd)
        {
            parkingBays[c.CurrentBay].CarId = -1;
            c.CurrentBay = -1;
        }
        if (dispatch is { Stage: RecoveryStage.Towing } tow) tow.Motor.Velocity = c.Velocity;
        if (c.Velocity > .05) c.Status = dispatch is null ? "Returning to Miller’s" : RepairTitle(dispatch);
        if (c.Trip) return true;
        c.ManeuverUntil = 0;
        c.Passed.Clear();
        c.Reversing = false;
        if (dispatch is { Stage: RecoveryStage.Responding } pickup)
        {
            pickup.Stage = RecoveryStage.Hitching;
            pickup.Since = elapsed;
            c.Status = RepairTitle(pickup);
        }
        else if (dispatch is { Stage: RecoveryStage.Towing } drop)
        {
            drop.Motor.Velocity = 0;
            drop.Motor.Parking = true;
            drop.Stage = RecoveryStage.Repair;
            drop.Since = elapsed;
            dispatch = null;
            var stand = parkingBays[towBase];
            FollowLanes(c, ServicePath(GarageExit, lanes[stand.LaneId])!, stand, null, fromGarage: true);
        }
        else
        {
            c.CurrentBay = towBase;
            c.TargetBay = -1;
            c.Parking = true;
            c.Occupants.Clear();
            driver.VehicleId = null;
            driver.Position = TowStand;
            c.Status = "Miller’s wrecker · on call";
        }
        return true;
    }

    // Worker reloads restore memories, not in-flight vehicles. A density edit
    // can also retire either end of the tow while the clock is paused.
    private void RetireRecoveries(bool reset)
    {
        foreach (var job in repairs.Values)
        {
            var c = job.Motor;
            if (!reset && c.Id < traffic && c.OwnerId < population && WreckerAvailable) continue;
            intelligence!.ReleaseDuty(c.OwnerId);
            breakdowns.CancelInspection(c.OwnerId);
            // An import can replace a job even with the driver already in
            // the cab. Break both sides of that association before respawn.
            if (c.Occupants.Remove(c.OwnerId))
            {
                var owner = neighbors[c.OwnerId];
                owner.VehicleId = null;
                ResetJourney(owner);
                owner.Node = NearestWalkNode(new(33, 33.4));
                owner.Position = walks[owner.Node].Position;
            }
            c.Broken = false;
            c.Passed.Clear();
            c.Boarding = 0;
            c.Pending = true;
            c.Trip = false;
            if (c.TargetBay >= 0) parkingBays[c.TargetBay].CarId = -1;
            c.TargetBay = -1;
            if (dispatch == job)
            {
                dispatch = null;
                var truck = cars[Wrecker];
                truck.Trip = false;
                truck.Pending = true;
                truck.Passed.Clear();
                truck.CurrentBay = truck.TargetBay = -1;
                truck.Occupants.Clear();
                var operatorOnDuty = neighbors[truck.OwnerId];
                operatorOnDuty.VehicleId = null;
                operatorOnDuty.Position = TowStand;
                operatorOnDuty.Node = NearestWalkNode(TowStand);
                truck.Status = "Miller’s wrecker · on call";
                parkingBays[towBase].CarId = -1;
            }
            repairs.Remove(c.Id);
        }
    }
}
