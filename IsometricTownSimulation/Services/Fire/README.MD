# Fire

`IsometricTownSimulation.Services.Fire`

[FirePose](FirePose.cs) describes an apartment fire in a town snapshot. It identifies the building and unit, tracks firefighting and rescue progress, and includes the responding engines.

## Related code

- [Fire](../../Events/Random/Fire.cs) — Coordinates the response to random alarms and player calls and produces the current fire snapshot.
- [EnginePose](../../Transportation/Vehicles/EnginePose.cs) — Describes one engine’s position, movement, duty, and door opening.
