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

    /// <summary>
    /// Builds the requested overlay or reuses a worker view for up to half a simulation second.
    /// Traffic signal changes, a new mode, and clock rollback force an earlier refresh.
    /// </summary>
    /// <returns>The current overlay, or <see langword="null"/> when debugging is off.</returns>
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
