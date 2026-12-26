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

    /// <summary>Creates the worker’s town and resets snapshot history, timing totals, and call counts.</summary>
    /// <param name="seed">Seed for the town whose settings and memories can be applied before the first frame.</param>
    [JSExport]
    public static void Initialize(int seed) => Reset(TownSimulation.CreateGame(seed, worker: true));

    /// <summary>Creates a worker town using the same setup as the local host.</summary>
    /// <param name="json">Serialized <see cref="TownSetupOptions"/> from the startup menu or save.</param>
    [JSExport]
    public static void InitializeSetup(string json) =>
        Reset(TownSimulation.CreateGame(TownSetupOptions.FromJson(json), worker: true));

    /// <summary>Begins a new snapshot stream and resets the worker's performance counters.</summary>
    /// <param name="town">Newly initialized town, before any memories are restored.</param>
    private static void Reset(TownSimulation town)
    {
        simulation = town;
        // Memories and configuration are applied before the first requested snapshot.
        snapshots = new WorkerSnapshots();
        helperMilliseconds = advanceMilliseconds = serializationMilliseconds = 0;
        helperSteps = advanceCalls = 0;
    }

    /// <summary>
    /// Advances the worker’s town and measures simulation and snapshot encoding time separately.
    /// </summary>
    /// <param name="seconds">Elapsed wall-clock seconds before speed adjustment.</param>
    /// <param name="useHelpers">Whether to send crowd calculations to helper workers for each fixed step.</param>
    /// <returns>A task yielding JSON for the initial full snapshot or the next incremental renderer update.</returns>
    /// <exception cref="InvalidOperationException">The worker has no initialized town.</exception>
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

    /// <summary>
    /// Sends packed observations to the helper pool and records the serialization and round-trip time.
    /// </summary>
    /// <param name="triples">Borrowed X, Z, and flag triples in resident ID order. Only the JSON copy leaves the worker.</param>
    /// <returns>
    /// A task yielding counts by resident ID, or <see langword="null"/> to compute locally if the pool disappears.
    /// </returns>
    /// <exception cref="InvalidOperationException">The helper response contains JSON null.</exception>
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

    /// <summary>Collects cumulative timings and snapshot sizes since worker initialization.</summary>
    /// <returns>JSON containing call counts, elapsed milliseconds, packet sizes in bytes, and debug update counts.</returns>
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

    /// <summary>Computes one batch of crowd counts against the full set of resident observations.</summary>
    /// <param name="agents">JSON array of X, Z, and flag triples for all residents in ID order.</param>
    /// <param name="start">First resident index to count, inclusive.</param>
    /// <param name="end">Resident index immediately after the batch, exclusive.</param>
    /// <returns>JSON array of counts for the requested range, beginning with the count for <paramref name="start"/>.</returns>
    /// <exception cref="JsonException">The observations cannot be parsed as a numeric array.</exception>
    /// <exception cref="ArgumentException">The observations are missing or contain invalid coordinates or flags.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The triples are incomplete or the requested range is invalid.</exception>
    [JSExport]
    public static string Crowds(string agents, int start, int end)
    {
        // Use generated metadata in both directions so Native AOT needs no reflection for helper messages.
        var observations = JsonSerializer.Deserialize(agents, WorkerJsonContext.Default.DoubleArray)
            ?? throw new ArgumentException("Crowding observations are missing.");
        var counts = Crowding.Calculate(observations, start, end);
        return JsonSerializer.Serialize(counts, WorkerJsonContext.Default.Int32Array);
    }

    /// <summary>Returns Step 1 details separately from routine inspector updates.</summary>
    [JSExport]
    public static string Eligibility(int residentId, double decisionId) =>
        Current.Brain.GetEligibility(residentId, checked((long)decisionId)) is { } trace
            ? JsonSerializer.Serialize(trace, WorkerJsonContext.Default.EligibilityTrace) : "null";

    [JSExport]
    public static string Coverage() => JsonSerializer.Serialize(Current.Coverage(), WorkerJsonContext.Default.DecisionCoverage);

    /// <summary>Serializes a resident or vehicle inspection for the browser.</summary>
    /// <param name="id">Entity identifier such as <c>person-12</c> or <c>car-3</c>.</param>
    /// <param name="detailed">Whether to include full inspector sections.</param>
    /// <param name="graph">Whether a compact resident inspection should include the decision graph.</param>
    /// <returns>Report JSON, or the JSON literal <c>null</c> when no report is available.</returns>
    [JSExport]
    public static string Inspect(string id, bool detailed, bool graph)
    {
        // The client calls JSON.parse even when the selected object has no inspector.
        var report = Current.Inspect(id, detailed, graph);
        return report is null ? "null" : JsonSerializer.Serialize(report, WorkerJsonContext.Default.InspectorReport);
    }

    /// <summary>Collects the worker’s current town bulletin.</summary>
    /// <returns>JSON array of incident reports and scheduled scenes.</returns>
    [JSExport]
    public static string Incidents() =>
        JsonSerializer.Serialize(Current.GetIncidents(), WorkerJsonContext.Default.SocietyIncidentArray);

    /// <summary>Requests an emergency response at an apartment court.</summary>
    /// <param name="buildingId">Court ID from the current town layout.</param>
    /// <returns>True when the fire and response were started.</returns>
    [JSExport]
    public static bool StartApartmentFire(string buildingId) => Current.StartApartmentFire(buildingId);

    /// <summary>Checks a scene is still live before pausing the worker’s town.</summary>
    /// <param name="id">Moment identifier selected from the renderer or bulletin.</param>
    /// <returns>Visit details as JSON, or the JSON literal <c>null</c> for an unavailable moment.</returns>
    [JSExport]
    public static string PauseForMoment(string id)
    {
        // A moment can expire after its bubble appears. JSON null tells the client to skip the visit.
        var visit = Current.PauseForMoment(id);
        return visit is null ? "null" : JsonSerializer.Serialize(visit, WorkerJsonContext.Default.MomentVisit);
    }

    /// <summary>Captures the worker’s current resident memories and simulation clock.</summary>
    /// <returns>Save data as JSON for storage under the current seed.</returns>
    [JSExport]
    public static string ExportMemory() => Current.ExportMemory();

    /// <summary>Restores a saved town history and invalidates the worker’s cached debug overlay.</summary>
    /// <param name="json">Memory JSON matching the worker’s town seed and capacities.</param>
    /// <exception cref="InvalidDataException">The saved data is malformed or incompatible.</exception>
    [JSExport]
    public static void ImportMemory(string json)
    {
        Current.ImportMemory(json);
        Current.WorkerDebug.Invalidate();
    }

    /// <summary>Updates the camera target used to schedule resident decision updates.</summary>
    /// <param name="x">World X coordinate of the camera target.</param>
    /// <param name="z">World Z coordinate of the camera target.</param>
    [JSExport]
    public static void Focus(double x, double z) => Current.SetFocus(x, z);

    /// <summary>Acknowledges that earlier commands in the serialized worker queue have finished.</summary>
    /// <returns>True once the queue reaches this command.</returns>
    [JSExport]
    public static bool Barrier() => true;

    /// <summary>
    /// Decodes a single browser control value, applies it to the town, and invalidates affected debug views.
    /// </summary>
    /// <param name="key">Town control name, such as <c>time</c> or <c>traffic</c>.</param>
    /// <param name="json">JSON string, number, or Boolean representing the new value.</param>
    /// <exception cref="JsonException">The supplied value is malformed JSON.</exception>
    /// <exception cref="ArgumentException">The JSON value is an object, array, or null.</exception>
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
