# Parking

`IsometricTownSimulation.Transportation.Parking`

Parking connects a lane to a specific stopping place, such as a curbside
space, bicycle rack, fuel pump, or tow truck stand.

## Main classes

- [ParkingManager](ParkingManager.cs) — Builds the lanes and bays, finds routes between them, and handles blocked arrivals and departures.
- [ParkingBay](ParkingBay.cs) — Records the space’s position, approach, exit, and assigned vehicle.

## Related folders

- [Roads](../Roads/) — Lane connections and maneuver checks.
- [Vehicles](../Vehicles/) — Bicycle rack construction and vehicle state.
