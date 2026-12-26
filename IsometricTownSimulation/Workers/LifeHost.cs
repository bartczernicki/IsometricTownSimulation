using IsometricTownSimulation.Events;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Snapshots;
using Microsoft.JSInterop;

namespace IsometricTownSimulation.Workers;

// Interop failures propagate to the UI/renderer boundary, which reports them.
#pragma warning disable BL0016
/// <summary>
/// Gives the Blazor app a single way to advance, inspect, and configure a town
/// running in a browser worker or on the main thread. Disposing the host drains
/// outstanding worker requests before shutting the worker down.
/// </summary>
public sealed class LifeHost : IAsyncDisposable
{
    private readonly TownSimulation? local;
    private readonly IJSObjectReference? worker;
    private WorkerSnapshots? renderer;

    private LifeHost(TownSimulation? local, IJSObjectReference? worker)
        => (this.local, this.worker) = (local, worker);

    public bool IsWorker => worker is not null;
    public IJSObjectReference? Worker => worker;

    /// <summary>Creates a town that runs on the browser’s main thread.</summary>
    /// <param name="seed">Seed for the initial population, routes, and events.</param>
    /// <returns>A host with an independent simulation and no background worker.</returns>
    public static LifeHost Local(int seed) => new(TownSimulation.CreateGame(seed), null);

    /// <summary>Starts the configured town on the browser's main thread.</summary>
    /// <param name="options">The same setup used for the resident preview or saved town.</param>
    /// <returns>A local host ready to restore memories or render its first frame.</returns>
    public static LifeHost Local(TownSetupOptions options) => new(TownSimulation.CreateGame(options), null);

    /// <summary>
    /// Creates and initializes the town in a browser worker, releasing the worker if initialization fails.
    /// </summary>
    /// <param name="module">JavaScript module exposing the worker factory.</param>
    /// <param name="seed">Seed used to initialize the worker’s town.</param>
    /// <returns>A task yielding the host once the worker is ready for simulation commands.</returns>
    public static Task<LifeHost> CreateWorkerAsync(IJSObjectReference module, int seed) =>
        StartWorkerAsync(module, seed);

    /// <summary>Starts a browser worker with the selected population, distributions and decision controls.</summary>
    /// <param name="module">JavaScript module exposing the worker factory.</param>
    /// <param name="options">The same setup used for the resident preview or saved town.</param>
    /// <returns>A task yielding a host ready to restore memories or render its first frame.</returns>
    public static Task<LifeHost> CreateWorkerAsync(IJSObjectReference module, TownSetupOptions options) =>
        StartWorkerAsync(module, options.ToJson());

    /// <summary>Initializes a worker and releases its browser resources if startup fails.</summary>
    /// <param name="module">JavaScript module exposing the worker factory.</param>
    /// <param name="setup">An integer seed for a default town or serialized settings for a configured town.</param>
    /// <returns>A task yielding the initialized worker host.</returns>
    private static async Task<LifeHost> StartWorkerAsync(IJSObjectReference module, object setup)
    {
        var worker = await module.InvokeAsync<IJSObjectReference>("createLifeWorker");
        try
        {
            await worker.InvokeVoidAsync("initialize", setup);
            return new LifeHost(null, worker);
        }
        catch
        {
            await worker.InvokeVoidAsync("terminate");
            await worker.DisposeAsync();
            throw;
        }
    }

    /// <summary>Advances the town on its owning thread and retrieves a complete frame.</summary>
    /// <param name="seconds">Wall-clock seconds since the last frame, before clamping and scaling.</param>
    /// <returns>A task yielding the current snapshot, including when the town is paused.</returns>
    public async Task<Snapshot> Advance(double seconds)
        => worker is null ? local!.Advance(seconds) : await worker.InvokeAsync<Snapshot>("advance", seconds);

    /// <summary>
    /// Advances the main-thread town and encodes the frame for JavaScript.
    /// Each host owns its stream so a seed switch starts with a full snapshot.
    /// </summary>
    /// <param name="seconds">Wall-clock seconds since the previous frame.</param>
    /// <returns>Full snapshot JSON on the first call and incremental updates thereafter.</returns>
    /// <exception cref="InvalidOperationException">This host runs the simulation in a worker.</exception>
    internal string AdvanceLocalRenderer(double seconds)
    {
        if (local is null) throw new InvalidOperationException("Only a local simulation can supply this stream.");
        return (renderer ??= new WorkerSnapshots()).Encode(local.Advance(seconds));
    }

    /// <summary>Applies one control change to the town on its owning thread.</summary>
    /// <param name="key">Name of the simulation control.</param>
    /// <param name="value">New string, number, or Boolean value for the control.</param>
    /// <returns>A task that completes when the change has been applied.</returns>
    public async Task Configure(string key, object value)
    {
        if (worker is null) local!.Configure(key, value);
        else await worker.InvokeVoidAsync("configure", key, value);
    }

    /// <summary>Loads the original eligibility checks only for the decision being inspected.</summary>
    public async Task<EligibilityTrace?> Eligibility(int residentId, long decisionId) =>
        worker is null ? local!.Brain.GetEligibility(residentId, decisionId)
            : await worker.InvokeAsync<EligibilityTrace?>("eligibility", residentId, decisionId);

    /// <summary>Reads the active population once, only while reviewing decision coverage.</summary>
    public async Task<DecisionCoverage> Coverage() => worker is null ? local!.Coverage() :
        await worker.InvokeAsync<DecisionCoverage>("coverage");

    /// <summary>Requests a report for a selected resident or vehicle.</summary>
    /// <param name="id">Entity ID such as <c>person-12</c> or <c>car-3</c>.</param>
    /// <param name="detailed">Whether to include the full inspector sections.</param>
    /// <param name="graph">Whether a compact resident report should include graph data.</param>
    /// <returns>A task yielding the report or <see langword="null"/> when no report is available.</returns>
    public async Task<InspectorReport?> Inspect(string id, bool detailed = true, bool graph = false)
        => worker is null ? local!.Inspect(id, detailed, graph) : await worker.InvokeAsync<InspectorReport?>("inspect", id, detailed, graph);

    /// <summary>Collects incident reports and scheduled scenes from the active town.</summary>
    /// <returns>A task yielding the current bulletin entries.</returns>
    public async Task<SocietyIncident[]> GetIncidents()
        => worker is null ? local!.GetIncidents() : await worker.InvokeAsync<SocietyIncident[]>("incidents");

    /// <summary>Requests a fire at the selected apartment court.</summary>
    /// <param name="buildingId">Building identifier from the town layout.</param>
    /// <returns>A task yielding true if the simulation started the response.</returns>
    public async Task<bool> StartApartmentFire(string buildingId)
        => worker is null ? local!.StartApartmentFire(buildingId) : await worker.InvokeAsync<bool>("startApartmentFire", buildingId);

    /// <summary>Rechecks a live scene and pauses the simulation only if it is still available.</summary>
    /// <param name="id">Scene identifier from the bulletin or a rendered moment.</param>
    /// <returns>A task yielding the visit details, or null if the scene expired or could not be found.</returns>
    public async Task<MomentVisit?> PauseForMoment(string id)
        => worker is null ? local!.PauseForMoment(id) : await worker.InvokeAsync<MomentVisit?>("pauseForMoment", id);

    /// <summary>Captures the active town’s persistent resident state and clock.</summary>
    /// <returns>A task yielding the memory JSON for this seed.</returns>
    public async Task<string> ExportMemory()
        => worker is null ? local!.ExportMemory() : await worker.InvokeAsync<string>("exportMemory");

    /// <summary>Restores resident history and rebuilds transient assignments for this host’s town.</summary>
    /// <param name="json">Save data from a town with the same seed and capacities.</param>
    /// <returns>A task that completes when the save has been applied.</returns>
    public async Task ImportMemory(string json)
    {
        if (worker is null) local!.ImportMemory(json);
        else await worker.InvokeVoidAsync("importMemory", json);
    }

    /// <summary>Sends the current camera target to the resident decision scheduler.</summary>
    /// <param name="x">World X coordinate of the target.</param>
    /// <param name="z">World Z coordinate of the target.</param>
    /// <returns>A task that completes after the host processes the focus update.</returns>
    public async Task SetFocus(double x, double z)
    {
        if (worker is null) local!.SetFocus(x, z);
        else await worker.InvokeVoidAsync("focus", x, z);
    }

    /// <summary>Drains outstanding commands and releases the worker even if draining fails.</summary>
    /// <returns>A task representing shutdown, already complete for a main-thread host.</returns>
    public async ValueTask DisposeAsync()
    {
        if (worker is null) return;
        try { await worker.InvokeVoidAsync("drain"); }
        finally
        {
            try { await worker.InvokeVoidAsync("terminate"); }
            finally { await worker.DisposeAsync(); }
        }
    }
}
#pragma warning restore BL0016
