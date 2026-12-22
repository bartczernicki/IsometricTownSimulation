# Random

`IsometricTownSimulation.Events.Random`

These events depend on chance and conditions in town. For example, a pedestrian accident needs a vehicle and a walker on conflicting paths at a crossing.

## Main classes

- [Incidents](Incidents.cs) — Runs separate random timers for apartment fires and crossing accidents. [Impact](Impact.cs) captures the collision.
- [Fire](Fire.cs) — Coordinates evacuation, rescue and firefighting after a random alarm or a player call.
- [Breakdowns](Breakdowns.cs) — Handles stalled vehicles and roadside inspections.
- [Fight](Fight.cs) — Stages a sidewalk scuffle and directs spectators.
- [Arrest](Arrest.cs) — Starts a police stop near Ott’s Bar at closing time.
- [Gatherings](Gatherings.cs) — Brings neighbors together to exchange news.
