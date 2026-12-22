using IsometricTownSimulation.Diagnostics;
using IsometricTownSimulation.Layouts;

namespace IsometricTownSimulation;

public sealed partial class TownSimulation
{
    // Only the renderer stream can reuse overlays. Native inspection always samples the current state.
    internal bool ThrottleWorkerDebug { get; init; }
    private DebugView? workerDebug;
    private double workerDebugAt;

    internal void InvalidateWorkerDebug() => workerDebug = null;

    private DebugView? SnapshotDebugView()
    {
        if (!ThrottleWorkerDebug) return MakeDebugView();
        if (workerDebug?.Mode == debugMode && elapsed >= workerDebugAt && elapsed - workerDebugAt < .5 &&
            (debugMode != "traffic" || !Layout.SignalSites.Any(s => SignalChanged(s.Node))))
            return workerDebug;
        workerDebugAt = elapsed;
        return workerDebug = MakeDebugView();

        bool SignalChanged(int id) => TownLayout.SignalPhaseAt(id, elapsed) != TownLayout.SignalPhaseAt(id, workerDebugAt);
    }
}
