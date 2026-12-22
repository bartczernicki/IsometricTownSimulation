# Diagnostics

`IsometricTownSimulation.Diagnostics`

Developer lenses draw overlays that reveal how the simulation works. The seven views cover navigation, traffic, intentions, perception, social ties, events, and occupancy.

## Main classes

- [Lens](Lens.cs) — Builds the selected overlay and caches each town’s navigation map.
- [DebugView](DebugView.cs) — Groups the lines and markers for one view.
- [DebugLine](DebugLine.cs) — Traces a path or connects two subjects.
- [DebugMarker](DebugMarker.cs) — Highlights a position or area and identifies its subject.

## Related folders

- [Workers](../Workers/) — [WorkerDebugCache](../Workers/WorkerDebugCache.cs) controls overlay refreshes when the simulation runs in a worker.
