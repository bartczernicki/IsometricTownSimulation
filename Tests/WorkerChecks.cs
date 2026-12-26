using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using IsometricTownSimulation;
using IsometricTownSimulation.Events;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Intelligence.Perception;
using IsometricTownSimulation.Snapshots;
using IsometricTownSimulation.Workers;

public static class WorkerChecks
{
    private static void Check(bool value, string message) { if (!value) throw new InvalidOperationException(message); }

    public static async Task Run()
    {
        var initial = TownSimulation.CreateGame(2046, worker: true);
        var direct = TownSimulation.CreateGame(2046, worker: true);
        foreach (var game in new[] { initial, direct })
        {
            game.Configure("traffic", 80);
            game.Configure("people", 300);
        }
        initial.Advance(0);
        Check(SnapshotJson.Serialize(initial.Advance(.2)) == SnapshotJson.Serialize(direct.Advance(.2)),
            "Requesting an opening frame changed the morning rush");
        CheckWorkerJson();
        CheckSampleFrames();
        CheckDeveloperLenses();
        CheckTransport();
        var points = Enumerable.Range(0, 40).Select(i => new AgentObservation(i,
            i < 12 ? 0 : (i - 20) * 4, i == 13 ? 4 : 0,
            i != 3, false, i == 4, i == 5 ? 2 : null, "idle")).ToArray();
        var spatial = new SpatialHash();
        var samples = points.Select(AgentSample.From).ToArray();
        spatial.Rebuild(samples);
        var results = Crowding.Calculate(points, 0, 13)
            .Concat(Crowding.Calculate(points, 13, 27)).Concat(Crowding.Calculate(points, 27, points.Length)).ToArray();
        var counts = new int[points.Length];
        spatial.FillCrowds(counts, samples);
        Check(counts.SequenceEqual(results) && counts[0] == 9, "Pairwise counting matches capped worker queries");
        var random = new Random(1946);
        var sparse = Enumerable.Range(0, 300).Select(i => new AgentObservation(i,
            i < 15 ? -8 + (i % 5) * 4 : random.NextDouble() * 94 - 47,
            i < 15 ? -4 + (i / 5) * 4 : random.NextDouble() * 129 - 43,
            i % 9 != 0, false, i % 13 == 0, i % 11 == 0 ? 1 : null, "idle")).ToArray();
        var packed = Crowding.Pack(sparse);
        var actual = Crowding.Calculate(packed, 0, 300);
        samples = sparse.Select(AgentSample.From).ToArray();
        spatial.Rebuild(samples);
        counts = new int[sparse.Length];
        spatial.FillCrowds(counts, samples);
        for (var i = 0; i < sparse.Length; i++)
        {
            var p = sparse[i];
            var expected = p.Active && !p.Inside ? Math.Min(9, sparse.Count(o => o.Active && !o.Inside &&
                o.VehicleId is null && Math.Pow(o.X - p.X, 2) + Math.Pow(o.Z - p.Z, 2) <= 16)) : 0;
            Check(actual[i] == expected && counts[i] == expected, $"Local and helper sparse queries match the original scan at {i}");
        }
        Check(actual.SequenceEqual(Crowding.Calculate(packed, 0, 101).Concat(Crowding.Calculate(packed, 101, 300))),
            "Partition boundaries preserve negative coordinates, exact radius and caps");
        var boundary = new double[] { 0, 0, 1, 4, 0, 1, Math.BitIncrement(4), 0, 1, Math.BitDecrement(-4), 0, 1 };
        Check(Crowding.Calculate(boundary, 0, 1)[0] == 2, "Exactly four units is included; adjacent representable values outside the radius are excluded");
        CheckSpatialBoundaries(spatial);
        foreach (var coordinate in new[] { double.MaxValue, double.NaN, double.NegativeInfinity })
        {
            try { Crowding.Calculate([coordinate, 0, 1], 0, 1); throw new InvalidOperationException("Invalid coordinate accepted"); }
            catch (ArgumentException) { }
        }

        var serial = new TownSimulation(2046, true);
        var parallel = new TownSimulation(2046, true);
        foreach (var town in new[] { serial, parallel }) { town.Configure("people", 300); town.Configure("traffic", 80); }
        foreach (var mode in new[] { "none", "intentions", "needs" })
        {
            serial.Configure("debug", mode);
            var snapshot = serial.Advance(0);
            Check(JsonSerializer.Serialize(snapshot, new JsonSerializerOptions(JsonSerializerDefaults.Web)) == SnapshotJson.Serialize(snapshot),
                $"Source-generated worker snapshot must preserve the exact web JSON for {mode}");
        }
        serial.Configure("debug", "none");
        var count = 0;
        Task<int[]?> Compute(AgentObservation[] agents)
        {
            count += 3;
            return Task.FromResult<int[]?>(Crowding.Calculate(agents, 0, 100)
                .Concat(Crowding.Calculate(agents, 100, 200)).Concat(Crowding.Calculate(agents, 200, agents.Length)).ToArray());
        }
        for (var i = 0; i < 600; i++)
        {
            var left = serial.Advance(.1);
            var right = await parallel.AdvanceParallel(.1, Compute);
            Check(JsonSerializer.Serialize(left) == JsonSerializer.Serialize(right), $"Parallel snapshot differs at {i}");
        }
        Check(count == 3600, "Three helper batches ran per fixed step");
        Check(serial.ExportMemory() == parallel.ExportMemory(), "Parallel cognition and memory match the serial simulation");

        var fallback = new TownSimulation(2046, true);
        var baseline = new TownSimulation(2046, true);
        for (var i = 0; i < 40; i++)
            Check(JsonSerializer.Serialize(baseline.Advance(.1)) ==
                JsonSerializer.Serialize(await fallback.AdvanceParallel(.1, _ => Task.FromResult<int[]?>(null))),
                "Unavailable helpers use the exact serial calculation");
        await CheckObservationOwnership();
        Console.WriteLine("Worker checks passed: crowding, observation ownership, density changes, simulation parity, memory and serial fallback.");
    }

    private static void CheckDeveloperLenses()
    {
        var town = new TownSimulation(2046, true);
        town.Configure("time", 16);
        // Let the afternoon events and social connections appear before inspecting them.
        for (var i = 0; i < 160; i++) town.Advance(.25);

        foreach (var (mode, kind) in new[]
        {
            ("navigation", "lane"), ("traffic", "stop"), ("social", "link"), ("perception", "range"),
            ("occupancy", "seat"), ("intentions", "intent"), ("events", "event")
        })
        {
            town.Configure("debug", mode);
            var view = town.Advance(0).Debug;
            Check(view?.Mode == mode && (view.Lines.Any(l => l.Kind == kind) || view.Markers.Any(m => m.Kind == kind)),
                $"The {mode} lens should show {kind} data");
        }

        var other = new TownSimulation(1946, true);
        town.Configure("debug", "navigation");
        other.Configure("debug", "navigation");
        var map = town.Advance(0).Debug;
        var otherMap = other.Advance(0).Debug;
        Check(map is not null && otherMap is not null && !ReferenceEquals(map, otherMap) &&
            ReferenceEquals(map, town.Advance(0).Debug),
            "Each town reuses its own navigation overlay");
    }

    private static void CheckWorkerJson()
    {
        // Use the former reflection-based serializer as the reference for the worker's exact JSON.
        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var json = WorkerJsonContext.Default;
        void CheckOutput(object? value, JsonTypeInfo type) =>
            Check(JsonSerializer.Serialize(value, type) == JsonSerializer.Serialize(value, type.Type, web),
                $"Worker JSON changed for {type.Type.Name}");

        void CheckNumbers<T>(string mixed, JsonTypeInfo<T[]> type)
        {
            foreach (var text in new[] { "[]", mixed })
            {
                var expected = JsonSerializer.Deserialize<T[]>(text, web)!;
                Check(expected.SequenceEqual(JsonSerializer.Deserialize(text, type)!),
                    $"Worker numeric input changed for {type.Type.Name}");
                CheckOutput(expected, type);
            }
            Check(JsonSerializer.Deserialize("null", type) is null, $"Worker null input changed for {type.Type.Name}");
        }

        CheckNumbers("""[-4.125,"2.5",1]""", json.DoubleArray);
        CheckNumbers("""[0,"3",9]""", json.Int32Array);
        CheckOutput(new InspectorReport("person-1", "Ada", "Clerk", "Walking", "Lunch",
            [new("Needs", [new("Hunger", "Half", .5)])], RecentMemories: ["Coffee & toast"]), json.InspectorReport);
        var brain = new IntelligenceWorld(capacity: 1, vehicleCapacity: 0);
        brain.Step(1, 1, 14, "clear", 1, [new(0, 5, 4, true, false, false, null, "standing")], []);
        var report = brain.Inspect(0);
        CheckOutput(report, json.InspectorReport);
        var copy = JsonSerializer.Deserialize(JsonSerializer.Serialize(report, json.InspectorReport), json.InspectorReport)!;
        var trace = copy.Sections.SelectMany(s => s.Rows).Single(r => r.Trace is not null).Trace!;
        var original = brain.GetDecisionTraces(0).Single();
        Check(trace.SelectedCandidate == original.SelectedCandidate && trace.RandomDraw == original.RandomDraw &&
            trace.Candidates.SequenceEqual(original.Candidates), "Worker inspection retains the recorded draw and utility factors");
        Check(copy.CurrentDecision?.ProbabilisticTrace?.RandomDraw == original.RandomDraw,
            "The worker's current decision retains the original sampling evidence");
        brain.RequestActivity(0, "clock", urgent: true);
        var reassigned = JsonSerializer.Serialize(brain.Inspect(0), json.InspectorReport);
        var replacement = JsonSerializer.Deserialize(reassigned, json.InspectorReport)!;
        Check(replacement.CurrentDecision?.InterruptedDecisionId == original.DecisionId &&
            replacement.DecisionHistory is [{ ProbabilisticTrace: null, Commitment: not null }, { ProbabilisticTrace: not null }],
            "Worker inspection retains the handoff and commitment without inventing a probability");
        CheckOutput(null, json.InspectorReport);
        CheckOutput(Array.Empty<SocietyIncident>(), json.SocietyIncidentArray);
        CheckOutput(new SocietyIncident[] { new("r1", "rain", null, false, "", .25, 12) }, json.SocietyIncidentArray);
        CheckOutput(new MomentVisit("rain", "Shower", "Market", -3, 1.5, true, null), json.MomentVisit);
        CheckOutput(null, json.MomentVisit);

        var metrics = new LifeWorkerMetrics(7, 3, 12.5, 2.25, .5, 10.25, 500, 40, 3_000_000_000L, 80, 2);
        var previous = new
        {
            advanceCalls = 7, helperSteps = 3, advanceMilliseconds = 12.5, helperMilliseconds = 2.25,
            serializationMilliseconds = .5, simulationMilliseconds = 10.25, FirstSnapshotBytes = 500,
            LastSnapshotBytes = 40, SnapshotBytes = 3_000_000_000L, MaxUpdateBytes = 80, DebugUpdates = 2
        };
        Check(JsonSerializer.Serialize(metrics, json.LifeWorkerMetrics) == JsonSerializer.Serialize(previous, web),
            "Worker metrics must preserve the anonymous object's exact web JSON");
    }

    private static void CheckSpatialBoundaries(SpatialHash spatial)
    {
        AgentObservation[] observations =
        [
            new(0, 128, -128, true, false, false, null, "idle"),
            new(1, 124, -128, true, false, false, null, "idle"),
            new(2, Math.BitDecrement(124), -128, true, false, false, null, "idle"),
            new(3, 128, -132, true, false, false, null, "idle"),
            new(4, 124, -128, true, false, false, 1, "driving"),
            new(5, 128, -127, true, false, true, null, "inside"),
            new(6, 127, -129, true, false, false, null, "idle")
        ];
        var samples = observations.Select(AgentSample.From).ToArray();
        var counts = new int[samples.Length];
        spatial.Rebuild(samples);
        spatial.FillCrowds(counts, samples);
        Check(counts.SequenceEqual(Crowding.Calculate(observations, 0, observations.Length)) &&
            counts[0] == 4 && counts[4] == 4 && counts[5] == 0,
            "Exact radius, diagonal pairs and riders agree across both edges of the direct grid");

        AgentSample[] driverOnly = [samples[4]];
        spatial.Rebuild(driverOnly);
        spatial.FillCrowds(counts, driverOnly);
        Check(counts.All(count => count == 0), "A rebuild clears both direct and overflow cells");
    }

    private static void CheckSampleFrames()
    {
        var world = new IntelligenceWorld(capacity: 3, vehicleCapacity: 2);
        var people = Enumerable.Range(0, 3).Select(i => new AgentSample(i, i, 0, true, false, false, null, "idle")).ToArray();
        var cars = Enumerable.Range(0, 2).Select(i => new VehicleSample(i, i, i, 0, 0, true, true, false, "parked", 0)).ToArray();
        world.StepSamples(0, 0, 12, "clear", 3, people, cars, null);
        people[0] = people[0] with { X = 9 };
        cars[0] = cars[0] with { State = "changed" };
        Check(world.Debug("perception").Points[0].X == 0 && world.InspectVehicle(0, false).Behavior == "parked",
            "A complete frame must survive the next write to the host buffers");

        world.StepSamples(.05, .05, 12, "clear", 2,
            [people[2], people[0], people[1] with { X = double.NaN }],
            [cars[1], cars[1] with { Yaw = double.NaN }], null);
        Check(world.Metrics.ActiveResidents == 1 && world.GetPerceptionRange(0) == 8 &&
            world.InspectVehicle(0, false).Behavior == "Not observed" && world.InspectVehicle(1, false).Behavior == "parked",
            "Reordered, invalid and out-of-population observations must still be filtered");

        world.StepSamples(.05, .1, 12, "clear", 3, people, cars, null);
        Check(world.Metrics.ActiveResidents == 3 && world.Debug("perception").Points[0].X == 9 &&
            world.InspectVehicle(0, false).Behavior == "changed", "A full frame must replace sparse indices");
        world.Step(.05, .15, 12, "clear", 3, [], []);
        Check(world.Metrics.ActiveResidents == 0 && world.InspectVehicle(1, false).Behavior == "Not observed",
            "Missing observations must not leak from a complete frame to a public step");
    }

    private static async Task CheckObservationOwnership()
    {
        var serial = new TownSimulation(1946, true);
        var external = new TownSimulation(1946, true);
        var worker = new TownSimulation(1946, true);
        var expectedInputs = new Queue<double[]>();
        AgentObservation[]? retained = null;
        string? retainedJson = null;
        double[]? scratch = null;
        var ticks = 0;

        async Task<int[]?> PublicHelper(AgentObservation[] agents)
        {
            var data = Crowding.Pack(agents);
            expectedInputs.Enqueue(data);
            await Task.Yield();
            if (retained is null)
            {
                retained = agents;
                retainedJson = JsonSerializer.Serialize(agents);
            }
            else
            {
                Check(!ReferenceEquals(agents, retained), "Each callback owns its array");
                // A caller replacing its copy must not alter the step cognition sees.
                agents[0] = agents[0] with { Active = !agents[0].Active, X = 999 };
            }
            return Crowding.Calculate(data, 0, agents.Length);
        }

        async Task<int[]?> PackedHelper(double[] data)
        {
            if (scratch is null)
            {
                scratch = data;
                var rejected = false;
                try { worker.Advance(.05); }
                catch (InvalidOperationException) { rejected = true; }
                Check(rejected, "Do not overwrite a pending parallel step");
            }
            await Task.Yield();
            Check(ReferenceEquals(data, scratch) && expectedInputs.Dequeue().SequenceEqual(data),
                "The same worker buffer holds exactly this step's public crowding triples through await");
            // Exercise loss and recovery of the helper during a multi-step advance.
            return ++ticks % 5 == 0 ? null : Crowding.Calculate(data, 0, data.Length / Crowding.Stride);
        }

        var prior = worker.Advance(.1);
        var priorJson = SnapshotJson.Serialize(prior);
        serial.Advance(.1);
        external.Advance(.1);
        foreach (var (people, cars) in new[] { (300, 80), (240, 60), (120, 30), (0, 0), (240, 60) })
        {
            foreach (var town in new[] { serial, external, worker })
            {
                town.Configure("people", people);
                town.Configure("traffic", cars);
            }
            for (var i = 0; i < 12; i++)
            {
                var expected = SnapshotJson.Serialize(serial.Advance(.1));
                var callback = await external.AdvanceParallel(.1, PublicHelper);
                var packed = await worker.Society.AdvancePacked(.1, PackedHelper);
                Check(expected == SnapshotJson.Serialize(callback) && expected == SnapshotJson.Serialize(packed),
                    $"Delayed and packed helpers preserve snapshots at {people}/{cars}, sample {i}");
            }
            var memory = serial.ExportMemory();
            Check(memory == worker.ExportMemory() && memory == external.ExportMemory(), $"Helper memory parity at {people}/{cars}");
        }
        Check(ticks == 120 && expectedInputs.Count == 0, "Two helper calls per advance at every density");
        Check(retained is not null && retainedJson == JsonSerializer.Serialize(retained), "Earlier callback observations stay immutable");
        Check(priorJson == SnapshotJson.Serialize(prior), "Earlier snapshots survive subsequent steps and density changes");

        try
        {
            await worker.Society.AdvancePacked(.05, _ => Task.FromException<int[]?>(new OperationCanceledException()));
            throw new InvalidOperationException("Helper cancellation was swallowed");
        }
        catch (OperationCanceledException) { }
        Check(worker.Advance(.05).Elapsed > prior.Elapsed, "A failed helper releases the observation buffer");
    }

    private static void CheckTransport()
    {
        var town = new TownSimulation(1946, true) { ThrottleWorkerDebug = true };
        town.Configure("people", 300);
        town.Configure("traffic", 80);
        var stream = new WorkerSnapshots();
        var first = town.Advance(0);
        Check(stream.Encode(first) == SnapshotJson.Serialize(first), "First worker snapshot carries complete metadata");
        var rooms = first.Apartments;
        var venues = first.Places;
        var moments = first.Moments;
        for (var i = 1; i <= 100; i++)
        {
            var snapshot = town.Advance(.1);
            using var packet = JsonDocument.Parse(stream.Encode(snapshot));
            var root = packet.RootElement;
            Check(root.TryGetProperty("apartments", out _) == !snapshot.Apartments.AsSpan().SequenceEqual(rooms),
                "Apartment updates are sent only when room state changes");
            rooms = snapshot.Apartments;
            Check(root.TryGetProperty("places", out var states) == !snapshot.Places.AsSpan().SequenceEqual(venues),
                "Venue updates are sent only when signs or headcounts change");
            venues = snapshot.Places;
            Check(root.TryGetProperty("moments", out var live) == !snapshot.Moments.AsSpan().SequenceEqual(moments),
                "Transmit the live list only when it changes");
            moments = snapshot.Moments;
            if (live.ValueKind == JsonValueKind.Array)
                Check(live.EnumerateArray().Select(m => m.GetProperty("id").GetString()).SequenceEqual(moments!.Select(m => m.Id)),
                    "Stable live identifiers across the worker bridge");
            if (states.ValueKind == JsonValueKind.Array)
                for (var j = 0; j < venues!.Length; j++)
                    Check(states[j].GetInt32() == venues[j].Visitors * 2 + (venues[j].Open ? 1 : 0),
                        "Venue state retains both opening status and headcount");
            Check(root.GetProperty("signals").EnumerateArray().Select(s => s.GetString()).SequenceEqual(snapshot.Signals!),
                "Signal phases match the same physical step");
            if (snapshot.Service is { } stop)
                Check(root.GetProperty("service").GetProperty("vehicleId").GetInt32() == stop.VehicleId,
                    "Fuel stops belong to the original vehicle");
            Check(root.GetProperty("sequence").GetInt32() == i && !root.TryGetProperty("layout", out _),
                "Worker updates are ordered and omit the static layout");
            Check(root.GetProperty("neighbors").GetArrayLength() == 300 && root.GetProperty("cars").GetArrayLength() == 80,
                "All pose slots are present in each frame");
            var sample = snapshot.Neighbors[i];
            var pose = root.GetProperty("neighbors")[i];
            Check(pose[0].GetDouble() == sample.X && pose[1].GetDouble() == sample.Z &&
                pose[2].GetDouble() == sample.Yaw && pose[4].GetDouble() == sample.Phase &&
                pose[6].GetDouble() == sample.ActionProgress, "Worker transport preserves exact doubles");
        }
        Check(stream.MaxUpdateBytes is > 0 and < 85_000, $"Oversized worker packet: {stream.MaxUpdateBytes} bytes");
        var gesture = town.Advance(0);
        gesture.Cars[0] = gesture.Cars[0] with { Driving = true, Responding = false, Boarding = false, Frustrated = true };
        using (var packet = JsonDocument.Parse(stream.Encode(gesture)))
            Check(packet.RootElement.GetProperty("cars")[0][10].GetInt32() == 9,
                "The gesture flag must not replace the driving lights or activate boarding");
        town.Configure("debug", "intentions");
        var firstDebug = town.Advance(0);
        stream.Encode(firstDebug);
        var cached = town.Advance(.1);
        using var omitted = JsonDocument.Parse(stream.Encode(cached));
        Check(ReferenceEquals(firstDebug.Debug, cached.Debug) && !omitted.RootElement.TryGetProperty("debug", out _),
            "A cached overlay is not generated or transmitted twice");
        town.Advance(.25);
        var refreshed = town.Advance(.2);
        stream.Encode(refreshed);
        Check(refreshed.Debug is not null && !ReferenceEquals(firstDebug.Debug, refreshed.Debug) && stream.DebugUpdates == 2,
            "The active debug overlay refreshes at the renderer cadence");
        town.Configure("debug", "none");
        using var cleared = JsonDocument.Parse(stream.Encode(town.Advance(0)));
        Check(cleared.RootElement.GetProperty("debug").ValueKind == JsonValueKind.Null, "Explicitly clear a disabled overlay");
        town.Configure("debug", "navigation");
        var map = town.Advance(0).Debug;
        Check(ReferenceEquals(map, town.Advance(.35).Debug) && ReferenceEquals(map, town.Advance(.35).Debug),
            "The static graph can be reused beyond the half-second refresh");
        town.Configure("debug", "traffic");
        while (town.Advance(0).Elapsed < 17.8) town.Advance(.1);
        town.WorkerDebug.Invalidate();
        var beforeAmber = town.Advance(0);
        var amber = town.Advance(.3);
        Check(beforeAmber.Signals![0] == "east-west" && amber.Signals![0] == "east-amber" &&
            !ReferenceEquals(beforeAmber.Debug, amber.Debug), "Changing lights immediately refresh the traffic lens");
        Console.WriteLine($"Full worker snapshot {stream.FirstSnapshotBytes:N0} bytes, largest ordinary update {stream.MaxUpdateBytes:N0} bytes.");
    }
}
