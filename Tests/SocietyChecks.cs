using System.Diagnostics;
using IsometricTownSimulation;
using IsometricTownSimulation.Events;
using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Residents;
using IsometricTownSimulation.Snapshots;
using IsometricTownSimulation.Transportation.Parking;
using IsometricTownSimulation.Transportation.Vehicles;

public static class SocietyChecks
{
    private static void Check(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
    private sealed record Journey(int VehicleId, double X, double Z, bool Driven = false, bool Exited = false);
    public static void Run(int seed = 1946, double time = 15.5, int seconds = 600)
    {
        var town = new TownSimulation(seed, true);
        town.Configure("time", time);
        if (seed != 1946) town.Configure("eventFrequency", 0.0);
        var initial = town.Advance(0);
        Check(initial.Neighbors.Length == 300 && initial.Cars.Length == 80, "Cognitive society has the scalable roster");
        Check(initial.Neighbors.Count(n => n.Active) == 240 && initial.Cars.Count(c => c.Active) == 60, "Initial society target");
        Check(initial.Cars.All(c => c.OwnerId >= 0), "Every authoritative vehicle has a resident owner");
        town.Configure("people", 300); town.Configure("traffic", 80);
        var watch = Stopwatch.StartNew();
        var moved = new HashSet<int>(); var boarded = new HashSet<int>(); var exited = new HashSet<int>();
        var drivenOwners = new HashSet<int>();
        var journeys = new Dictionary<int, Journey>();
        var completed = new HashSet<int>(); var lateCompleted = new HashSet<int>();
        var states = new HashSet<string>();
        var maximumMoving = 0;
        var stopped = new Dictionary<int, double>(); var longestWait = 0.0;
        var blocked = new double[initial.Cars.Length];
        var longestRoadblock = 0d;
        var longestWaitDetail = "";
        var longestWaitId = -1;
        var previous = town.Advance(0);
        for (var tick = 0; tick < seconds * 20; tick++)
        {
            var next = town.Advance(.05);
            var newBoarders = next.Neighbors.Where(n => n.Active && n.VehicleId.HasValue && !previous.Neighbors[n.Id].VehicleId.HasValue).ToArray();
            if (newBoarders.Length > 0)
            {
                town.Configure("debug", "intentions"); var goals = town.Advance(0).Debug!.Lines; town.Configure("debug", "none");
                foreach (var n in newBoarders) journeys[n.Id] = new(n.VehicleId!.Value, goals[n.Id].X2, goals[n.Id].Z2);
            }
            maximumMoving = Math.Max(maximumMoving, next.Cars.Count(c => c.Active && c.Velocity > .2));
            if (tick < 2400 || tick % 20 == 0) VerifyFootprints(next);
            foreach (var c in next.Cars.Where(c => c.Active))
            {
                Check(double.IsFinite(c.X) && double.IsFinite(c.Z), "Finite scaled vehicle pose");
                if (c.Velocity > .2) moved.Add(c.Id);
                // Count every stopped second, including time behind a breakdown.
                var waiting = c.Occupants!.Length > 0 && !c.Broken && c.Velocity < .05;
                var roadblock = waiting && town.BreakdownInPath(c.Id);
                blocked[c.Id] = !waiting ? 0 : blocked[c.Id] + (roadblock ? .05 : 0);
                longestRoadblock = Math.Max(longestRoadblock, blocked[c.Id]);
                stopped[c.Id] = !waiting ? 0 : stopped.GetValueOrDefault(c.Id) + .05;
                if (stopped[c.Id] > longestWait)
                { longestWait = stopped[c.Id]; longestWaitId = c.Id; longestWaitDetail = $"car {c.Id} at {next.Elapsed:F2}s, {c.X:F2},{c.Z:F2}, {c.Status}"; }
            }
            foreach (var n in next.Neighbors.Where(n => n.Active))
            {
                Check(double.IsFinite(n.X) && double.IsFinite(n.Z), "Finite scaled resident pose");
                states.Add(n.State);
                if (n.VehicleId.HasValue) boarded.Add(n.Id);
                if (previous.Neighbors[n.Id].VehicleId.HasValue && !n.VehicleId.HasValue && drivenOwners.Contains(n.Id)) exited.Add(n.Id);
                if (journeys.TryGetValue(n.Id, out var journey))
                {
                    if (n.VehicleId == journey.VehicleId && next.Cars[journey.VehicleId].Velocity > .2)
                        journey = journey with { Driven = true };
                    if (previous.Neighbors[n.Id].VehicleId == journey.VehicleId && !n.VehicleId.HasValue && journey.Driven)
                        journey = journey with { Exited = true };
                    journeys[n.Id] = journey;
                    if (journey.Exited && !n.VehicleId.HasValue && !n.Walking &&
                        Math.Sqrt(Math.Pow(n.X - journey.X, 2) + Math.Pow(n.Z - journey.Z, 2)) < 2)
                    {
                        town.Configure("debug", "intentions"); var goal = town.Advance(0).Debug!.Lines[n.Id]; town.Configure("debug", "none");
                        if (Math.Abs(goal.X2 - journey.X) < .01 && Math.Abs(goal.Z2 - journey.Z) < .01)
                        {
                            completed.Add(n.Id);
                            if (next.Elapsed > seconds - 300) lateCompleted.Add(n.Id);
                            journeys.Remove(n.Id);
                        }
                    }
                }
                if (n.VehicleId is { } carId)
                {
                    Check(next.Cars[carId].Occupants!.Contains(n.Id), "Walking/driving state agrees with occupants");
                    if (next.Cars[carId].Kind == "police")
                        Check(n.Role == "officer" || n.Activity == "police" && n.Appearance?.Category != "child",
                            "Only officers and detained adults ride in the police wagon");
                    else Check(next.Cars[carId].OwnerId == n.Id, "The same resident owns, boards and drives the vehicle");
                    if (next.Cars[carId].Velocity > .2) drivenOwners.Add(n.Id);
                    Check(Math.Sqrt(Math.Pow(n.X - next.Cars[carId].X, 2) + Math.Pow(n.Z - next.Cars[carId].Z, 2)) < .001, "Occupants follow actual car pose");
                }
            }
            previous = next;
        }
        Console.WriteLine($"Scaled final car states: {string.Join("; ", previous.Cars.Where(c => c.Active).GroupBy(c => c.Status).Select(g => $"{g.Key}={g.Count()}"))}; moved IDs {string.Join(",", moved.Order())}");
        Console.WriteLine($"Longest wait: {longestWait:F2}s, {longestWaitDetail}. Longest hold in a breakdown queue {longestRoadblock:F2}s.");
        town.Configure("debug", "intentions");
        var intents = town.Advance(0).Debug!.Lines;
        foreach (var c in previous.Cars.Where(c => c.Occupants!.Length > 0).Concat(longestWaitId >= 0 ? new[] { previous.Cars[longestWaitId] } : []).DistinctBy(c => c.Id))
        {
            Console.WriteLine($"Journey {c.Id}: {c.Status} at {c.X:F1},{c.Z:F1}; {string.Join("; ", town.Inspect($"car-{c.Id}")!.Sections.Last().Rows.Select(r => $"{r.Label}={r.Value}"))}");
            if (c.Status == "Yielding to a neighbor")
                foreach (var n in previous.Neighbors.Where(n => n.Active && !n.Inside && Math.Abs(n.X - c.X) < 5 && Math.Abs(n.Z - c.Z) < 5).Take(6))
                    Console.WriteLine($"Nearby foot: {n.Id} at {n.X:F2},{n.Z:F2}, {n.State}; activity {n.Activity}; destination {intents[n.Id].X2:F2},{intents[n.Id].Z2:F2}");
        }
        if (longestWait >= 120)
        {
            foreach (var c in previous.Cars.Where(c => c.Active && Math.Abs(c.X + 20) < 16 && Math.Abs(c.Z - 20) < 16))
                Console.WriteLine($"Junction nine vehicle {c.Id}: {c.X:F2},{c.Z:F2}, yaw {c.Yaw:F2}, {c.Status}; {string.Join("; ", town.Inspect($"car-{c.Id}")!.Sections.Last().Rows.Select(r => $"{r.Label}={r.Value}"))}");
            foreach (var n in previous.Neighbors.Where(n => n.Active && !n.Inside && Math.Abs(n.X + 20) < 12 && Math.Abs(n.Z - 20) < 12))
                Console.WriteLine($"Junction nine foot {n.Id}: {n.X:F2},{n.Z:F2}, {n.State}, walking={n.Walking}");
            foreach (var n in previous.Neighbors.Where(n => n.Active && (n.State == "crossing" || n.State == "Waiting for a vehicle to clear")).Take(12))
                Console.WriteLine($"Blocked crossing: {n.Id} at {n.X:F2},{n.Z:F2}, {n.State}");
        }
        Check(moved.Count >= 12 && boarded.Count >= 12 && exited.Count >= 10 && maximumMoving >= 3, $"Multiple real autonomous owned journeys complete; moved={moved.Count}, boarded={boarded.Count}, exited={exited.Count}, concurrent={maximumMoving}");
        Check(longestWait < 180, $"Non-breakdown journeys stay within the three-minute congestion budget: {longestWait:F1}s");
        Check(stopped.Values.All(wait => wait < 120), "No two-minute stale in-flight wait remains at the end of the soak");
        Check(completed.Count >= 8 && lateCompleted.Count >= 3, $"Unchanged-goal journeys reach their final walking destination, including the last 300s: {completed.Count} complete / {lateCompleted.Count} late");
        var report = town.Inspect("car-0")!;
        Check(report.Sections.Any(s => s.Title.Contains("Needs", StringComparison.OrdinalIgnoreCase)), "Vehicle inspector includes owner needs");
        Check(report.Sections.Any(s => s.Title.Contains("telemetry")), "Vehicle inspector includes physical route telemetry");
        var saved = town.ExportMemory();
        var restored = new TownSimulation(seed, true); restored.ImportMemory(saved);
        var restoredTick = restored.Advance(.1);
        Check(restoredTick.Elapsed > previous.Elapsed, "Memory reload aligns and advances the authoritative clock");
        foreach (var lens in new[] { "navigation", "traffic", "social", "perception", "occupancy", "intentions", "events" })
        {
            town.Configure("debug", lens); Check(town.Advance(0).Debug?.Mode == lens, $"Developer lens {lens}");
        }
        Check(town.Inspect("parked-92") is null, "Scenery does not request a nonexistent vehicle inspector");
        Console.WriteLine($"PASS · cognitive 300/80 · {seconds} simulated seconds in {watch.Elapsed.TotalSeconds:F2}s native · {moved.Count} cars moved / {boarded.Count} boarded / {exited.Count} exited / {completed.Count} same-goal arrivals / {lateCompleted.Count} late arrivals / {maximumMoving} concurrent / {longestWait:F1}s longest wait / {stopped.Values.Max():F1}s unfinished wait · {states.Count} physical states · memory reload and seven lenses");
        VerifyDensityPairs("traffic");
        VerifyDensityPairs("people");
    }

    public static void VerifyFootprints(Snapshot snapshot)
    {
        var cars = snapshot.Cars.Where(c => c.Active).ToArray();
        foreach (var c in cars)
        {
            var (x, z, _, _, length, width) = Hull(c);
            var center = new Point(c.X, c.Z);
            Check(ParkingManager.ClearOfBuildings(center, center, c.Yaw, c.Kind),
                $"Vehicle {c.Id} at {c.X:F2},{c.Z:F2} enters an obstacle at {snapshot.Elapsed:F2}s");
            foreach (var n in snapshot.Neighbors.Where(n => n.Active && !n.Inside && !n.VehicleId.HasValue))
            {
                if (Math.Abs(n.X - x) > 4 || Math.Abs(n.Z - z) > 4) continue;
                var along = (n.X - x) * Math.Sin(c.Yaw) + (n.Z - z) * Math.Cos(c.Yaw);
                var side = (n.X - x) * Math.Cos(c.Yaw) - (n.Z - z) * Math.Sin(c.Yaw);
                Check(Math.Abs(along) >= length - .01 || Math.Abs(side) >= width - .01,
                    $"Resident {n.Id} at {n.X:F2},{n.Z:F2} enters physical {c.Kind} {c.Id} at {c.X:F2},{c.Z:F2}, yaw {c.Yaw:F2}, {c.Status} at {snapshot.Elapsed:F1}s ({n.State})");
            }
        }
        for (var a = 0; a < cars.Length; a++) for (var b = a + 1; b < cars.Length; b++)
        {
            var first = cars[a]; var second = cars[b];
            if (Math.Abs(first.X - second.X) > 6 || Math.Abs(first.Z - second.Z) > 6) continue;
            var one = Hull(first); var two = Hull(second); var separated = false;
            foreach (var (x, z) in new[] { (one.Fx, one.Fz), (one.Fz, -one.Fx), (two.Fx, two.Fz), (two.Fz, -two.Fx) })
            {
                var extent = one.Length * Math.Abs(one.Fx * x + one.Fz * z) + one.Width * Math.Abs(one.Fz * x - one.Fx * z)
                    + two.Length * Math.Abs(two.Fx * x + two.Fz * z) + two.Width * Math.Abs(two.Fz * x - two.Fx * z);
                if (Math.Abs((two.X - one.X) * x + (two.Z - one.Z) * z) >= extent - .02) { separated = true; break; }
            }
            Check(separated, $"Vehicle {first.Id}/{second.Id} physical bodies overlap at {snapshot.Elapsed:F2}s");
        }
    }

    private static (double X, double Z, double Fx, double Fz, double Length, double Width) Hull(CarPose c)
    {
        var shift = c.Kind == "delivery" ? -.33 : c.Kind == "fire" ? -.22 : 0;
        return (c.X + Math.Sin(c.Yaw) * shift, c.Z + Math.Cos(c.Yaw) * shift, Math.Sin(c.Yaw), Math.Cos(c.Yaw),
            c.Kind == "delivery" ? 2.54 : c.Kind == "fire" ? 2.44 : c.Kind == "bicycle" ? 1.45 : 2.25, c.Kind == "bicycle" ? .6 : 1.21);
    }

    private static void VerifyDensityPairs(string key)
    {
        var town = new TownSimulation(1946, true);
        Snapshot snapshot = town.Advance(0);
        ResidentPose? driver = null;
        for (var tick = 0; tick < 6000 && driver is null; tick++)
        {
            snapshot = town.Advance(.1);
            driver = snapshot.Neighbors.FirstOrDefault(n => n.VehicleId is { } id && snapshot.Cars[id].Velocity > .2);
        }
        Check(driver is not null, "Find an actual in-flight owner before density retirement");
        var vehicle = driver!.VehicleId!.Value;
        town.Configure(key, key == "traffic" ? vehicle : driver.Id);
        var retired = town.Advance(0);
        Check(retired.Neighbors[driver.Id].VehicleId is null && retired.Cars[vehicle].Occupants!.Length == 0, $"Retire {key} without a stranded owner");
        town.Configure(key, key == "traffic" ? 80 : 300);
        var restored = town.Advance(.1);
        Check(restored.Neighbors[driver.Id].VehicleId is null || restored.Cars[vehicle].Active, $"Restore {key} coherently");
        Console.WriteLine($"PASS · in-flight {key} decrease/restoration · owner {driver.Id}, vehicle {vehicle} · safe cancellation and released occupancy");
    }

    public static void RunIncidents(string? memoryOutput = null)
    {
        var town = new TownSimulation(2046, true);
        town.Configure("eventFrequency", 3);
        var incidents = new Dictionary<string, SocietyIncident>();
        var repairs = new HashSet<string>();
        var inspected = new HashSet<int>();
        var reboarded = new HashSet<int>();
        // Run with natural traffic, then give the last motorist time to
        // collect the car. Do not generate fresh calls during the drain.
        for (var tick = 0; tick < 18000; tick++)
        {
            if (tick == 10000) town.Configure("eventFrequency", 0);
            var snapshot = town.Advance(.1);
            foreach (var car in snapshot.Cars)
            {
                if (car.Hood > 0)
                {
                    var driver = snapshot.Neighbors[car.OwnerId];
                    Check(driver.VehicleId == null && !car.Occupants!.Contains(driver.Id) && car.Velocity == 0,
                        "Stationary vehicle with its driver outside");
                    var curbDistance = (driver.Z - car.Z) * Math.Sin(car.Yaw) - (driver.X - car.X) * Math.Cos(car.Yaw);
                    Check(curbDistance > 1.4 && curbDistance < 1.95, "Check the engine from the curb side of the lane");
                    if (car.Hood == 1 && driver.Interaction?.Kind == "inspecting") inspected.Add(car.Id);
                }
                if (inspected.Contains(car.Id) && car.Hood == 0 && car.Occupants!.Contains(car.OwnerId)) reboarded.Add(car.Id);
            }
            foreach (var incident in town.GetIncidents())
            {
                incidents[incident.Id] = incident;
                if (incident.Kind != "breakdown" || !incident.Resolved ||
                    !incident.Resolution.StartsWith("Assistance completed by ", StringComparison.Ordinal) ||
                    !repairs.Add(incident.Id)) continue;

                // Verify when the repair is observed. Episodic memory is bounded and
                // can legitimately evict a completed action before the soak ends.
                using var memory = System.Text.Json.JsonDocument.Parse(town.ExportMemory());
                var memories = memory.RootElement.GetProperty("residents").EnumerateArray()
                    .SelectMany(r => r.GetProperty("memories").EnumerateArray());
                Check(memories.Any(m => m.GetProperty("eventId").GetString() == incident.Id &&
                    m.GetProperty("kind").GetString() == "activity" &&
                    m.GetProperty("text").GetString()!.StartsWith("Completed assist", StringComparison.Ordinal) &&
                    m.GetProperty("at").GetDouble() >= incident.Started && m.GetProperty("at").GetDouble() < incident.Expires),
                    $"Miller’s garage repair {incident.Id} has truthful same-incident completed-action memory");
                Check(incident.TargetId is int id && !snapshot.Cars[id].Broken,
                    $"The vehicle for {incident.Id} resumed service after assistance");
            }
            if (tick >= 10000 && snapshot.Repairs is not { Length: > 0 }) break;
        }
        Check(reboarded.Count > 0, "At least one real driver checks the motor and reboards");
        var breakdowns = incidents.Values.Count(e => e.Kind == "breakdown");
        Check(repairs.Count > 0 && repairs.Count == breakdowns && inspected.SetEquals(reboarded),
            $"Every driver should reclaim their own car. Completed {repairs.Count} of {breakdowns} repairs.");
        var exported = town.ExportMemory();
        if (memoryOutput is not null) File.WriteAllText(memoryOutput, exported);
        Console.WriteLine($"PASS · natural physical incidents · seed2046/240/60 · 1000 seconds plus collection · {repairs.Count} same-incident repairs / {breakdowns} breakdowns · {exported.Length} memory characters");
    }
}
