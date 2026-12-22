# Events

`IsometricTownSimulation.Events`

This folder connects events in town to the bulletin. A bulletin entry can outlast the scene, so visiting an event requires finding its current participants and location.

## Main classes

- [EventCoordinator](EventCoordinator.cs) — Owns the random event handlers and coordinates fire calls and evacuations.
- [DailyScene](DailyScene.cs) — Defines a Saturday scene and its time window.
- [SocietyIncident](SocietyIncident.cs) — Records a bulletin entry and its outcome.
- [Moments](Moments.cs) — Finds [live scenes](LiveMoment.cs), pauses the simulation and prepares the [camera view and story](MomentVisit.cs) for a visit.

## Subfolders

- [Random](Random/) — Incidents triggered by chance or local conditions.
- [Scheduled](Scheduled/) — Scenes and recurring events driven by the clock.
