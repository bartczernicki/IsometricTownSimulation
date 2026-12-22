# Fuel

`IsometricTownSimulation.Services.Fuel`

This folder handles a vehicle’s detour to the gas station, from reserving a pump to resuming the original journey.

## Main classes

- [FuelService](FuelService.cs) — Selects an eligible vehicle, directs the mechanic to the pump, and manages refueling and departure.
- [ServicePose](ServicePose.cs) — Reports the vehicle, attendant, pump location, and progress of the stop.

## Related folders

- [Parking](../../Transportation/Parking/) — Service bays and routes into and out of the station.
