using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IsometricTownSimulation;
using IsometricTownSimulation.Intelligence;

public static class EngineChecks
{
    public static void Run(string output)
    {
        var town = new TownSimulation(2046, true);
        town.Configure("people", 300); town.Configure("traffic", 80);
        town.Configure("time", 14); town.Configure("eventFrequency", 0);
        for (var i = 0; i < 400; i++) town.Advance(.05);
        var state = town.Advance(0);
        var agents = state.Neighbors.Select(n => new AgentObservation(n.Id, n.X, n.Z, n.Active,
            n.Walking, n.Inside, n.VehicleId, n.State)).ToArray();
        var json = JsonSerializer.Serialize(agents);
        var packedJson = JsonSerializer.Serialize(Crowding.Pack(agents));
        object Measure(Action action, int iterations)
        {
            for (var i = 0; i < 100; i++) action();
            var allocated = GC.GetAllocatedBytesForCurrentThread();
            var watch = Stopwatch.StartNew();
            for (var i = 0; i < iterations; i++) action();
            watch.Stop();
            return new { iterations, milliseconds = watch.Elapsed.TotalMilliseconds,
                bytes = GC.GetAllocatedBytesForCurrentThread() - allocated };
        }
        var crowding = Measure(() => Crowding.Calculate(agents, 0, agents.Length), 20_000);
        var transport = Measure(() =>
        {
            var data = JsonSerializer.Deserialize<AgentObservation[]>(json)!;
            Crowding.Calculate(data, 0, 100);
        }, 5_000);
        var packedTransport = Measure(() =>
            Crowding.Calculate(JsonSerializer.Deserialize<double[]>(packedJson)!, 0, 100), 5_000);
        var snapshot = Measure(() => town.Advance(0), 2_000);
        var tick = Measure(() => town.Advance(.05), 2_000);
        var memory = town.ExportMemory();
        var result = new { area = town.Layout.PlayableArea, people = 300, vehicles = 80,
            crowding, transport, packedTransport, snapshot, tick, observationCharacters = json.Length,
            packedCharacters = packedJson.Length,
            snapshotHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(town.Advance(0))))),
            memoryHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(memory))) };
        var report = JsonSerializer.Serialize(result);
        File.WriteAllText(output, report);
        File.WriteAllText(output + ".memory.json", memory);
        Console.WriteLine(report);
    }
}
