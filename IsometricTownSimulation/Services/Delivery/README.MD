# Delivery

`IsometricTownSimulation.Services.Delivery`

[SupplierPose](SupplierPose.cs) describes a driver unloading a delivery truck. It gives the renderer the driver’s position, facing direction, current action, and progress at the receiving door.

## Related code

- [Deliveries](../../Events/Scheduled/Deliveries.cs) — Schedules supply runs to the market, diner, and tavern and coordinates each handoff.
- [VisitorPose](../../Transportation/Vehicles/VisitorPose.cs) — Carries the driver’s pose alongside the truck’s position and remaining cargo.
