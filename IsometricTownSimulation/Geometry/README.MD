# Geometry

`IsometricTownSimulation.Geometry`

The simulation uses the horizontal X–Z plane to measure distances, find nearby objects, and check whether a person or vehicle has room to move.

## Main classes

- [Point](Point.cs) — Represents a position or displacement.
- [BodyHull](BodyHull.cs) — Describes a vehicle’s footprint and orientation.
- [SceneGeometry](SceneGeometry.cs) — Checks walking paths and standing room around obstacles.
- [SpatialCells](SpatialCells.cs) — Groups nearby residents and vehicles into grid cells for quick lookup.

## Related folders

- [Layouts](../Layouts/) — Locations of buildings, roads, and other fixed features.
