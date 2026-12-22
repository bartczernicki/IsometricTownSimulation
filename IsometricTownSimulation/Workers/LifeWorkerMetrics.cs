namespace IsometricTownSimulation.Workers;

/// <summary>
/// Reports cumulative worker timings, snapshot sizes, and update counts for
/// measuring simulation performance and tuning the number of helper workers.
/// </summary>
internal sealed record LifeWorkerMetrics(
    int AdvanceCalls, int HelperSteps, double AdvanceMilliseconds, double HelperMilliseconds,
    double SerializationMilliseconds, double SimulationMilliseconds, int FirstSnapshotBytes,
    int LastSnapshotBytes, long SnapshotBytes, int MaxUpdateBytes, int DebugUpdates);
