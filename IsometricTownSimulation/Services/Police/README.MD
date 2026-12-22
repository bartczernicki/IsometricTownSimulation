# Police

`IsometricTownSimulation.Services.Police`

This folder coordinates police shifts and patrols and tracks how officers respond to incidents, escort passengers, and return to the station.

## Main classes

- [PoliceDispatch](PoliceDispatch.cs) — Assigns officers and directs the police wagon.
- [PoliceRun](PoliceRun.cs) — Tracks one assignment, including the officer, curbside stop, and people involved.
- [PoliceStage](PoliceStage.cs) — Identifies the current step, such as patrol, boarding, or booking.

## Related folders

- [Random events](../../Events/Random/) — [Fight](../../Events/Random/Fight.cs) and [Arrest](../../Events/Random/Arrest.cs) initiate incidents that involve the police.
