# Residents

`IsometricTownSimulation.Residents`

This folder connects a resident’s decisions to what you see in the town, from crossing a street to stepping aside for a driver.

## Main classes

- [Society](Society.cs) — Samples the town, moves residents and vehicles, and builds the next snapshot.
- [Resident](Resident.cs) — Tracks one person’s position, route, and current activity.
- [ResidentPose](ResidentPose.cs) — Describes that person’s appearance and movement for the renderer.
- [Courtesy](Courtesy.cs) — Helps pedestrians make room for waiting drivers.
- [Stories](Stories.cs) — Explains residents’ plans, outings, and social encounters.

## Related folders

- [Intelligence](../Intelligence/) — How residents choose their goals.
- [Housing](../Housing/) — Home assignments and daily routines.
