# Snapshots

`IsometricTownSimulation.Snapshots`

A snapshot captures the town at one instant. The browser and replay checks use the same data for the clock, residents, vehicles, places, and live events.

## Main classes

- [Snapshot](Snapshot.cs) — Collects the current state and all visible poses. The `Neighbors` property contains [ResidentPose](../Residents/ResidentPose.cs) records.
- [SnapshotJson](SnapshotJson.cs) — Serializes a complete snapshot as JSON.
- [SnapshotJsonContext](SnapshotJsonContext.cs) — Supplies generated JSON metadata for full snapshots and individual updates.

## Related folders

- [Workers](../Workers/) — Sends the initial snapshot and compact updates to the renderer.
