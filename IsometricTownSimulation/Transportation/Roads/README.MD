# Roads

`IsometricTownSimulation.Transportation.Roads`

This folder models the street and walking networks. It also contains the
checks that decide when a vehicle can turn or a pedestrian can take a detour.

## Main classes

- [Node](Node.cs) and [Lane](Lane.cs) — Represent connected locations and one-way street segments.
- [Route](Route.cs) and [Stop](Stop.cs) — Describe a vehicle’s path and the junctions along it.
- [Traffic](Traffic.cs) — Tracks active trips, queues, and opportunities to pass a signal.
- [Maneuvers](Maneuvers.cs) — Checks the space a vehicle needs to turn or cross a junction.
- [WalkDetours](WalkDetours.cs) — Finds short walking paths around obstructions.
