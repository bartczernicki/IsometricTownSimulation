# Workers

`IsometricTownSimulation.Workers`

This folder connects the Blazor app to the simulation, whether the town runs in a browser worker or on the main thread.

## Main classes

- [LifeHost](LifeHost.cs) — Gives the app one interface for both execution modes.
- [LifeWorker](LifeWorker.cs) — Handles JavaScript commands and delegates crowd counts to helper workers.
- [WorkerSnapshots](WorkerSnapshots.cs) — Sends a full first snapshot followed by compact updates.
- [WorkerJsonContext](WorkerJsonContext.cs) — Supplies JSON metadata for worker messages.
- [WorkerDebugCache](WorkerDebugCache.cs) — Reuses overlays between refreshes and detects traffic signal changes.
- [LifeWorkerMetrics](LifeWorkerMetrics.cs) — Records timings, update counts, and snapshot sizes.

## Related folders

- [Snapshots](../Snapshots/) — The full town state and its JSON format.
