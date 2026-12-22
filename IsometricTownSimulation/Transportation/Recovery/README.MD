# Recovery

`IsometricTownSimulation.Transportation.Recovery`

This folder follows a disabled vehicle from roadside inspection to the
workshop and back to its owner.

## Main classes

- [VehicleRecovery](VehicleRecovery.cs) — Dispatches the tow truck, coordinates repairs, and arranges collection.
- [Recovery](Recovery.cs) — Tracks one vehicle, its incident, the workshop slot, and the original destination.
- [RecoveryStage](RecoveryStage.cs) — Identifies the current step, such as hitching, towing, or repair.
- [RecoveryPose](RecoveryPose.cs) — Reports the vehicle IDs, workshop bay, and repair progress to the renderer.

## Related folders

- [Random events](../../Events/Random/) — [Breakdowns](../../Events/Random/Breakdowns.cs) selects vehicles and handles the driver’s initial inspection.
