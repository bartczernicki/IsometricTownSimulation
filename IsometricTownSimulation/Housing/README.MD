# Housing

`IsometricTownSimulation.Housing`

This folder connects residents to apartment buildings, front doors, and rooms. It also determines when they return home, sleep, wake up, and leave.

## Main classes

- [Homes](Homes.cs) — Assigns homes and manages daily routines.
- [Household](Household.cs) — Stores one resident’s home, schedule, commute, and current [HomePhase](HomePhase.cs).
- [Neighborhood](Neighborhood.cs) — Connects entrances to footpaths and reports room occupancy.
- [ApartmentPose](ApartmentPose.cs) — Tells the renderer whether a room is occupied or lit and whether the resident is asleep.

## Related folders

- [Commuting](../Transportation/Commuting/) — Trips between home and work.
