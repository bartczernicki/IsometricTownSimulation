using IsometricTownSimulation.Residents;
using IsometricTownSimulation.Transportation.Recovery;
using IsometricTownSimulation.Workers;

namespace IsometricTownSimulation;

public sealed partial class TownSimulation
{
    // Place two actual drivers on long, clear road links. Submit both calls
    // before the same tick so that the dispatch queue and both reservations
    // are exercised independently of the random event rate.
    private void StartCalls(bool byLamp = false)
    {
        Configure("eventFrequency", 0);
        Configure("people", 84);
        Configure("traffic", 4);
        Advance(0);
        foreach (var id in new[] { 0, 2 })
        {
            var motor = cars[id];
            var driver = neighbors[motor.OwnerId];
            Parking.Bays[motor.CurrentBay].CarId = -1;
            motor.CurrentBay = -1;
            motor.Position = new(-2.5, id == 0 ? 21.65 : -18.35);
            motor.Yaw = Math.PI / 2;
            if (byLamp && id == 2)
            {
                motor.Position = new(21.65, -4.535);
                motor.Yaw = Math.PI;
            }
            motor.Trip = true;
            motor.Parking = false;
            motor.DepartureEnd = 0;
            motor.ParkingStart = 40;
            motor.TripX = 13;
            motor.TripZ = 37.1;
            motor.Occupants.Add(driver.Id);
            driver.VehicleId = id;
            driver.Position = motor.Position;
        }
        Society.RebuildSpatialIndex();
        foreach (var motor in cars.Where(c => c.Id is 0 or 2))
        {
            if (Events.Breakdowns.FaultPriority(motor.Id) == 0) throw new Exception("Expected a recoverable mid-block motor");
            Intelligence!.NotifyEvent("breakdown", "Stalled motor", motor.Position.X, motor.Position.Z, 3600, motor.Id);
        }
    }

    private void CheckRoadsideLamp()
    {
        StartCalls(byLamp: true);
        var owner = neighbors[cars[2].OwnerId];
        // Straight across from the hood is a lamp. The owner must reach
        // the same curb without walking through the lamp or waiting forever.
        for (var tick = 0; tick < 400; tick++)
        {
            var before = owner.Position;
            Advance(FixedStep);
            if (owner.Activity != "recovery") continue;
            if (!SceneGeometry.WalkingPathClear(before, owner.Position))
                throw new InvalidOperationException("Owner walked through a lamp after inspecting the motor.");
            if (!Courtesy.OnRoad(owner.Position)) return;
        }
        throw new InvalidOperationException("Owner stayed in the road after inspecting the motor beside a lamp.");
    }

    private void CheckTowCourtesy()
    {
        // The cab has already entered the workshop. Its passenger car
        // swings across the sidewalk before the body straightens out.
        Configure("traffic", 0);
        traffic = 4;
        var motor = cars[0];
        motor.Pending = false;
        motor.Position = new(24.05, 26.5);
        motor.Yaw = 1.957;
        var tail = Society.VehicleHull(new(24.12, 26.5), 1.91, motor.Kind);
        var incident = Intelligence!.NotifyEvent("breakdown", "Entering the garage", 24, 26);
        Recovery.Dispatch = new(motor, incident, 0, Parking.Lanes[0], Parking.Lanes[1]) { Stage = RecoveryStage.Towing, WaitingForWalker = tail };
        var pedestrian = neighbors[21];
        pedestrian.Position = new(25.1, 27.558);
        Society.RebuildSpatialIndex();
        if (Society.InsideVehicle(pedestrian.Position, motor) || !Society.PointInsideVehicle(pedestrian.Position, tail) ||
            !Courtesy.GiveDriverRoom(pedestrian, FixedStep) || pedestrian.CourtesyPoint is not { } refuge ||
            Courtesy.OnRoad(refuge) || Society.PointInsideVehicle(refuge, tail))
            throw new InvalidOperationException("A pedestrian did not make room for the tail of a tow at Miller's");
    }

    internal void CheckRecovery()
    {
        new TownSimulation(1946, true).CheckTowCourtesy();
        new TownSimulation(1946, true).CheckRoadsideLamp();
        static void Check(bool value, string message)
        {
            if (!value) throw new InvalidOperationException(message);
        }
        StartCalls();
        var initial = Advance(.05);
        Check(initial.Repairs is { Length: 2 } && Recovery.Repairs.Values.Select(r => r.Slot).Distinct().Count() == 2,
            "Two calls must reserve separate bays");
        var stream = new WorkerSnapshots();
        stream.Encode(initial);
        var calls = Recovery.Repairs.Values.ToArray();
        var seen = new HashSet<(int, RecoveryStage)>();
        var arrivals = new Dictionary<int, double>();
        var testedPause = false;
        for (var tick = 0; tick < 6000 && Recovery.Repairs.Count > 0; tick++)
        {
            var snap = Advance(.2);
            if (tick % 3 == 0) SocietyChecks.VerifyFootprints(snap);
            if (Recovery.Repairs.Count == 2)
                Check(cars.Take(traffic).All(c => Events.Breakdowns.FaultPriority(c.Id) == 0), "Full workshop admitted a third call");
            foreach (var j in Recovery.Repairs.Values)
            {
                var c = j.Motor;
                Check(!j.Call.Resolved && snap.Moments!.Any(m => m.Id == j.Call.Id && m.Car == c.Id &&
                    m.X == c.Position.X && m.Z == c.Position.Z), "Lost the live camera anchor");
                if (j.Stage == RecoveryStage.Towing)
                {
                    Check(c.Occupants.Count == 0 && cars[VehicleRecovery.Wrecker].Occupants.Contains(cars[VehicleRecovery.Wrecker].OwnerId),
                        "Only the actual wrecker operator can drive the tow");
                    Check(Math.Abs(c.Position.Distance(cars[VehicleRecovery.Wrecker].Position) - VehicleRecovery.TowGap) < .01,
                        $"Tow gap changed for motor {c.Id} at {elapsed:F2}s");
                }
                if (!seen.Add((c.Id, j.Stage))) continue;
                using var json = System.Text.Json.JsonDocument.Parse(stream.Encode(snap));
                Check(json.RootElement.GetProperty("repairs").GetArrayLength() == Recovery.Repairs.Count, "Missing worker repair update");
                if (j.Stage == RecoveryStage.Repair)
                {
                    arrivals.Add(c.Id, j.Since);
                    Check(j.Door == 1 && Math.Abs(c.Position.X - 30.3) < .01 && Math.Abs(c.Position.Z - j.Z) < .01,
                        "Car did not enter the reserved open bay");
                    if (testedPause) continue;
                    testedPause = true;
                    Configure("paused", true);
                    Configure("time", 0);
                    Check(Advance(.35).Elapsed == snap.Elapsed && j.Stage == RecoveryStage.Repair,
                        "A clock edit advanced the workshop");
                    Configure("paused", false);
                }
                if (j.Stage == RecoveryStage.Ready)
                    Check(Math.Abs(j.Since - arrivals[c.Id] - VehicleRecovery.RepairDuration) <= FixedStep && hour == 0,
                        "Repair duration must be five unpaused hours, including at fixed midnight");
                if (j.Stage == RecoveryStage.Departing)
                    Check(!c.Broken && neighbors[c.OwnerId].VehicleId == c.Id, "Owner must collect their own motor");
            }
        }
        Check(Recovery.Repairs.Count == 0 && calls.All(j => j.Call.Resolved && seen.Contains((j.Motor.Id, RecoveryStage.Towing)) &&
            seen.Contains((j.Motor.Id, RecoveryStage.Departing))), "Both owners must drive out of the garage");
        var smaller = new TownSimulation(2046, true);
        smaller.StartCalls();
        while (smaller.Recovery.Dispatch?.Stage != RecoveryStage.Towing && smaller.elapsed < 300) smaller.Advance(.2);
        Check(smaller.Recovery.Dispatch?.Stage == RecoveryStage.Towing, "No tow to interrupt");
        smaller.Configure("paused", true);
        smaller.Configure("traffic", 0);
        Check(smaller.Advance(0).Repairs!.Length == 0 && smaller.Events.Breakdowns.InspectionCount == 0, "Stale job after density edit");
        smaller.Configure("traffic", 4);
        Check(smaller.Advance(0).Cars[VehicleRecovery.Wrecker].Active, "The wrecker did not return to its stand");
        Console.WriteLine("PASS · two tows, physical clearance, paired doors, fixed midnight, elapsed repairs, return trips and reset");
    }
}
