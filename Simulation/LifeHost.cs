using Americana.Simulation.Intelligence;
using Microsoft.JSInterop;

namespace Americana.Simulation;

// Interop failures propagate to the UI/renderer boundary, which reports them.
#pragma warning disable BL0016
public sealed class LifeHost : IAsyncDisposable
{
    private readonly TownSimulation? local;
    private readonly IJSObjectReference? worker;
    private WorkerSnapshots? renderer;

    private LifeHost(TownSimulation? local, IJSObjectReference? worker)
        => (this.local, this.worker) = (local, worker);

    public bool IsWorker => worker is not null;
    public IJSObjectReference? Worker => worker;
    public static LifeHost Local(int seed) => new(TownSimulation.CreateGame(seed), null);

    public static async Task<LifeHost> CreateWorkerAsync(IJSObjectReference module, int seed)
    {
        var worker = await module.InvokeAsync<IJSObjectReference>("createLifeWorker");
        try
        {
            await worker.InvokeVoidAsync("initialize", seed);
            return new LifeHost(null, worker);
        }
        catch
        {
            await worker.InvokeVoidAsync("terminate");
            await worker.DisposeAsync();
            throw;
        }
    }

    // Both execution modes return the same authoritative snapshot to the renderer.
    public async Task<TownSimulation.Snapshot> Advance(double seconds)
        => worker is null ? local!.Advance(seconds) : await worker.InvokeAsync<TownSimulation.Snapshot>("advance", seconds);

    // When workers are unavailable, Blazor still serializes every call into JS.
    // Give this town its own compact stream so a new seed starts with a full
    // snapshot and cannot disturb the previous town if the switch fails.
    internal string AdvanceLocalRenderer(double seconds)
    {
        if (local is null) throw new InvalidOperationException("Only a local simulation can supply this stream.");
        return (renderer ??= new WorkerSnapshots()).Encode(local.Advance(seconds));
    }

    public async Task Configure(string key, object value)
    {
        if (worker is null) local!.Configure(key, value);
        else await worker.InvokeVoidAsync("configure", key, value);
    }
    public async Task<InspectorReport?> Inspect(string id, bool detailed = true)
        => worker is null ? local!.Inspect(id, detailed) : await worker.InvokeAsync<InspectorReport?>("inspect", id, detailed);
    public async Task<TownSimulation.SocietyIncident[]> GetIncidents()
        => worker is null ? local!.GetIncidents() : await worker.InvokeAsync<TownSimulation.SocietyIncident[]>("incidents");
    public async Task<bool> StartApartmentFire(string buildingId)
        => worker is null ? local!.StartApartmentFire(buildingId) : await worker.InvokeAsync<bool>("startApartmentFire", buildingId);
    public async Task<TownSimulation.MomentVisit?> PauseForMoment(string id)
        => worker is null ? local!.PauseForMoment(id) : await worker.InvokeAsync<TownSimulation.MomentVisit?>("pauseForMoment", id);
    public async Task<string> ExportMemory()
        => worker is null ? local!.ExportMemory() : await worker.InvokeAsync<string>("exportMemory");
    public async Task ImportMemory(string json)
    {
        if (worker is null) local!.ImportMemory(json);
        else await worker.InvokeVoidAsync("importMemory", json);
    }
    public async Task SetFocus(double x, double z)
    {
        if (worker is null) local!.SetFocus(x, z);
        else await worker.InvokeVoidAsync("focus", x, z);
    }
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
