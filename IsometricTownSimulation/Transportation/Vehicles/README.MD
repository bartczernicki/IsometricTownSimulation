# Vehicles

`IsometricTownSimulation.Transportation.Vehicles`

This folder holds vehicle state and the poses sent to the renderer.
It also handles bicycles, passing traffic, and delivery trucks.

## Main classes

- [Car](Car.cs) — Tracks a vehicle’s route, motion, occupants, and parking state.
- [Bicycles](Bicycles.cs) — Builds racks and coordinates bicycle parking and rider status.
- [Visitors](Visitors.cs) — Routes vehicles between town entrances, loading stops, and exits.
- [CarPose](CarPose.cs), [EnginePose](EnginePose.cs), and [VisitorPose](VisitorPose.cs) — Describe resident vehicles, fire engines, and visiting vehicles in a snapshot.

## Related folders

- [Scheduled events](../../Events/Scheduled/) — [Deliveries](../../Events/Scheduled/Deliveries.cs) schedules truck arrivals and cargo handoffs.
