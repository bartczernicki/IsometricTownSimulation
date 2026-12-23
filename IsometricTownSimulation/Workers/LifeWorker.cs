using System.Diagnostics;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using System.Text.Json;
using IsometricTownSimulation.Intelligence;

namespace IsometricTownSimulation.Workers;

/// <summary>
/// Exposes simulation commands to JavaScript in the browser worker. The owning
/// worker advances the town and encodes snapshots. Helper workers can calculate
/// crowding counts for a subset of residents.
/// </summary>
[SupportedOSPlatform("browser")]
public static partial class LifeWorker
{
    private static TownSimulation? simulation;
    private static WorkerSnapshots snapshots = null!;
    private static double helperMilliseconds, advanceMilliseconds, serializationMilliseconds;
    private static int helperSteps, advanceCalls;

    [JSExport]
    public static void Initialize(int seed)
    {
        simulation = TownSimulation.CreateGame(seed, worker: true);
        // Memories and configuration are applied before the first requested snapshot.
        snapshots = new WorkerSnapshots();
        helperMilliseconds = advanceMilliseconds = serializationMilliseconds = 0;
        helperSteps = advanceCalls = 0;
    }

    [JSExport]
    public static async Task<string> Advance(double seconds, bool useHelpers)
    {
        var start = Stopwatch.GetTimestamp();
        // A single worker can count neighbors in the town's existing spatial grid.
        // Pack positions and flags only when other workers share the calculation.
        var result = useHelpers
            ? await Current.Society.AdvancePacked(seconds, CalculateCounts)
            : Current.Advance(seconds);
        advanceMilliseconds += Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        advanceCalls++;
        var serializeStart = Stopwatch.GetTimestamp();
        var json = snapshots.Encode(result);
        serializationMilliseconds += Stopwatch.GetElapsedTime(serializeStart).TotalMilliseconds;
        return json;
    }

    private static async Task<int[]?> CalculateCounts(double[] triples)
    {
        var helperStart = Stopwatch.GetTimestamp();
        // Packing has already happened inside AdvancePacked. Helper time covers
        // serialization and the round trip to JS. Only the JSON leaves this worker,
        // so the town can safely overwrite its numeric buffer on the next step.
        var agents = JsonSerializer.Serialize(triples, WorkerJsonContext.Default.DoubleArray);
        var response = await CalculateCrowding(agents, triples.Length / Crowding.Stride);
        helperMilliseconds += Stopwatch.GetElapsedTime(helperStart).TotalMilliseconds;
        helperSteps++;
        // A pool can disappear mid-step. The simulation computes that step locally.
        return response.Length == 0 ? null : JsonSerializer.Deserialize(response, WorkerJsonContext.Default.Int32Array)
            ?? throw new InvalidOperationException("Life worker returned invalid crowding data.");
    }

    [JSExport]
    public static string Metrics()
    {
        // A named record lets the JSON generator preserve the fields read by worker tuning.
        var metrics = new LifeWorkerMetrics(
            advanceCalls, helperSteps, advanceMilliseconds, helperMilliseconds, serializationMilliseconds,
            advanceMilliseconds - helperMilliseconds,
            snapshots.FirstSnapshotBytes, snapshots.LastSnapshotBytes, snapshots.SnapshotBytes,
            snapshots.MaxUpdateBytes, snapshots.DebugUpdates);
        return JsonSerializer.Serialize(metrics, WorkerJsonContext.Default.LifeWorkerMetrics);
    }

    [JSImport("calculateCrowding", "life-crowding")]
    private static partial Task<string> CalculateCrowding(string agents, int count);

    [JSExport]
    public static string Crowds(string agents, int start, int end)
    {
        // Use generated metadata in both directions so Native AOT needs no reflection for helper messages.
        var observations = JsonSerializer.Deserialize(agents, WorkerJsonContext.Default.DoubleArray)
            ?? throw new ArgumentException("Crowding observations are missing.");
        var counts = Crowding.Calculate(observations, start, end);
        return JsonSerializer.Serialize(counts, WorkerJsonContext.Default.Int32Array);
    }

    [JSExport]
    public static string Inspect(string id, bool detailed, bool graph)
    {
        // The client calls JSON.parse even when the selected object has no inspector.
        var report = Current.Inspect(id, detailed, graph);
        return report is null ? "null" : JsonSerializer.Serialize(report, WorkerJsonContext.Default.InspectorReport);
    }

    [JSExport]
    public static string Incidents() =>
        JsonSerializer.Serialize(Current.GetIncidents(), WorkerJsonContext.Default.SocietyIncidentArray);

    [JSExport]
    public static bool StartApartmentFire(string buildingId) => Current.StartApartmentFire(buildingId);

    [JSExport]
    public static string PauseForMoment(string id)
    {
        // A moment can expire after its bubble appears. JSON null tells the client to skip the visit.
        var visit = Current.PauseForMoment(id);
        return visit is null ? "null" : JsonSerializer.Serialize(visit, WorkerJsonContext.Default.MomentVisit);
    }

    [JSExport]
    public static string ExportMemory() => Current.ExportMemory();

    [JSExport]
    public static void ImportMemory(string json)
    {
        Current.ImportMemory(json);
        Current.WorkerDebug.Invalidate();
    }

    [JSExport]
    public static void Focus(double x, double z) => Current.SetFocus(x, z);

    [JSExport]
    public static bool Barrier() => true;

    [JSExport]
    public static void Configure(string key, string json)
    {
        using var document = JsonDocument.Parse(json);
        var element = document.RootElement;
        object value = element.ValueKind switch
        {
            JsonValueKind.String => element.GetString()!,
            JsonValueKind.Number => element.GetDouble(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw new ArgumentException("Unsupported configuration value.")
        };
        Current.Configure(key, value);
        if (key is "debug" or "traffic" or "people" or "time" or TownSimulation.BarClosing or "weather" or "clearWeather")
            Current.WorkerDebug.Invalidate();
    }

    private static TownSimulation Current => simulation ?? throw new InvalidOperationException("Life worker is not initialized.");
}
