using System.Text.Json;
using Americana.Simulation;
using Americana.Simulation.Intelligence;

public static class WorkerChecks
{
    private static void Check(bool value, string message) { if (!value) throw new InvalidOperationException(message); }

    public static async Task Run()
    {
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
}
