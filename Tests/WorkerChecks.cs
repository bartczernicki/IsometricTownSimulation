using System.Text.Json;
using Americana.Simulation;
using Americana.Simulation.Intelligence;

public static class WorkerChecks
{
    private static void Check(bool value, string message) { if (!value) throw new InvalidOperationException(message); }

    public static async Task Run()
    {
        CheckTransport();
        var points = Enumerable.Range(0, 40).Select(i => new AgentObservation(i,
            i < 12 ? 0 : (i - 20) * 4, i == 13 ? 4 : 0,
            i != 3, false, i == 4, i == 5 ? 2 : null, "idle")).ToArray();
        var spatial = new SpatialHash(); spatial.Rebuild(points);
        var results = Crowding.Calculate(points, 0, 13)
            .Concat(Crowding.Calculate(points, 13, 27)).Concat(Crowding.Calculate(points, 27, points.Length)).ToArray();
        foreach (var p in points)
        {
            var expected = p.Active && !p.Inside ? spatial.Nearby(p.X, p.Z, 4).Take(9).Count() : 0;
            Check(results[p.Id] == expected, $"Crowding parity for resident {p.Id}: {results[p.Id]} != {expected}");
        }
        var random = new Random(1946);
        var sparse = Enumerable.Range(0, 300).Select(i => new AgentObservation(i,
            i < 15 ? -8 + (i % 5) * 4 : random.NextDouble() * 94 - 47,
            i < 15 ? -4 + (i / 5) * 4 : random.NextDouble() * 129 - 43,
            i % 9 != 0, false, i % 13 == 0, i % 11 == 0 ? 1 : null, "idle")).ToArray();
        var packed = Crowding.Pack(sparse);
        var actual = Crowding.Calculate(packed, 0, 300);
        for (var i = 0; i < sparse.Length; i++)
        {
            var p = sparse[i];
            var expected = p.Active && !p.Inside ? Math.Min(9, sparse.Count(o => o.Active && !o.Inside &&
                o.VehicleId is null && Math.Pow(o.X - p.X, 2) + Math.Pow(o.Z - p.Z, 2) <= 16)) : 0;
            Check(actual[i] == expected, $"Sparse query matches original scan at {i}");
        }
        Check(actual.SequenceEqual(Crowding.Calculate(packed, 0, 101).Concat(Crowding.Calculate(packed, 101, 300))),
            "Partition boundaries preserve negative coordinates, exact radius and caps");
        var boundary = new double[] { 0, 0, 1, 4, 0, 1, Math.BitIncrement(4), 0, 1, Math.BitDecrement(-4), 0, 1 };
        Check(Crowding.Calculate(boundary, 0, 1)[0] == 2, "Exactly four units is included; adjacent representable values outside the radius are excluded");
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
        Console.WriteLine("Worker checks passed: capped crowding edge cases, three-part simulation parity, memory and serial fallback.");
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
        town.InvalidateWorkerDebug();
        var beforeAmber = town.Advance(0);
        var amber = town.Advance(.3);
        Check(beforeAmber.Signals![0] == "east-west" && amber.Signals![0] == "east-amber" &&
            !ReferenceEquals(beforeAmber.Debug, amber.Debug), "Changing lights immediately refresh the traffic lens");
        Console.WriteLine($"Full worker snapshot {stream.FirstSnapshotBytes:N0} bytes, largest ordinary update {stream.MaxUpdateBytes:N0} bytes.");
    }
}
