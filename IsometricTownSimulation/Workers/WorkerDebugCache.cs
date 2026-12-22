using IsometricTownSimulation.Diagnostics;
using IsometricTownSimulation.Layouts;

namespace IsometricTownSimulation.Workers;

/// <summary>
/// Reuses a worker's debug overlay between refreshes and invalidates traffic views when signals change.
/// </summary>
internal sealed class WorkerDebugCache(TownSimulation town)
{
    private DebugView? workerDebug;
    private double workerDebugAt;

    internal void Invalidate() => workerDebug = null;

    internal DebugView? GetView()
    {
        if (!town.ThrottleWorkerDebug) return town.Lens.Build();
        if (workerDebug?.Mode == town.DebugMode && town.Elapsed >= workerDebugAt && town.Elapsed - workerDebugAt < .5 &&
            (town.DebugMode != "traffic" || !town.Layout.SignalSites.Any(s => SignalChanged(s.Node))))
            return workerDebug;
        workerDebugAt = town.Elapsed;
        workerDebug = town.Lens.Build();
        return workerDebug;

        bool SignalChanged(int id) => TownLayout.SignalPhaseAt(id, town.Elapsed) != TownLayout.SignalPhaseAt(id, workerDebugAt);
    }
}
