# Intelligence

`IsometricTownSimulation.Intelligence`

Residents use observations, memories and personal needs to decide what to do next.
The [intelligence guide](../../docs/INTELLIGENCE.md) explains how these decisions work.

## Main classes

- [IntelligenceWorld](IntelligenceWorld.cs) — Processes observations and produces an [AgentIntent](AgentIntent.cs) for each resident.
- [Mind](IntelligenceWorld.Mind.cs) — Tracks one resident’s needs, emotions, relationships and current goal.
- [GoapPlanner](GoapPlanner.cs) — Plans the steps to reach a selected goal.
- [SpatialHash](SpatialHash.cs) — Finds nearby pedestrians and counts crowds.
- [TownEvent](TownEvent.cs) — Records incidents and how many residents know about them.
- [WorldMemory](WorldMemory.cs) and [ResidentMemory](ResidentMemory.cs) — Hold town and resident data for saving and restoring memories.

## Subfolders

- [DecisionMaking](DecisionMaking/) — Scores activities, samples the next goal and determines how long the activity lasts.

## Related folders

- [Residents](../Residents/) — Turns decisions into movement and interactions.
