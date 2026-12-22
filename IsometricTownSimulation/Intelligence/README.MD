# Intelligence

`IsometricTownSimulation.Intelligence`

Each resident decides what to do from physical observations, memories and personal needs.
The [intelligence guide](../../docs/INTELLIGENCE.md) covers the algorithms and public API.

## Main classes

- [IntelligenceWorld](IntelligenceWorld.cs) — Coordinates updates in resident order, manages shared reservations and produces each [AgentIntent](AgentIntent.cs).
- [Mind](IntelligenceWorld.Mind.cs) — Holds one resident’s state, seeded random stream and current plan.
- [TownEvent](TownEvent.cs) — Records incidents and how many residents know about them.
- [WorldMemory](WorldMemory.cs) and [ResidentMemory](ResidentMemory.cs) — Hold town and resident data for saving and restoring memories.

## Subfolders

- [Perception](Perception/) — Indexes observations and counts nearby pedestrians.
- [Motivation](Motivation/) — Updates needs, then adjusts emotions to the new levels.
- [BehaviorTrees](BehaviorTrees/) — Gives urgent situations priority over routine choices.
- [DecisionMaking](DecisionMaking/) — Scores eligible activities, samples a goal and determines its duration.
- [Planning](Planning/) — Finds the steps needed to achieve the goal, including prerequisites.
- [Social](Social/) — Evaluates conversation invitations and updates relationships.
- [Memory](Memory/) — Retains experiences and discoveries and tracks who knows about each event.

## Related folders

- [Residents](../Residents/) — Turns decisions into movement and interactions.
