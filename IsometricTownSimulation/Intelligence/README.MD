# Intelligence

`IsometricTownSimulation.Intelligence`

Each resident decides what to do from physical observations, memories and personal needs.
The [intelligence guide](../../docs/INTELLIGENCE.md) covers the algorithms and public API.

## Main classes

- [IntelligenceWorld](IntelligenceWorld.cs) — Coordinates updates in resident order, manages shared reservations and produces each [AgentIntent](AgentIntent.cs).
- [Mind](IntelligenceWorld.Mind.cs) — Holds one resident’s state, seeded random stream and current plan.
- [Decision queries](Decisions.cs) — `GetCurrentDecision` explains the active commitment. `GetDecisionHistory` returns the latest 16 decisions across all types, newest first.
- [ChoiceEstimate](ChoiceEstimate.cs) — Gives the score, probability, distance and weighted contributions for one eligible activity.
- [DecisionMemory](DecisionMemory.cs) — Retains the winner, alternatives and sampling evidence used by [DecisionTrace](DecisionMaking/DecisionTrace.cs).
- [TownEvent](TownEvent.cs) — Records incidents and how many residents know about them.
- [WorldMemory](WorldMemory.cs) and [ResidentMemory](ResidentMemory.cs) — Hold town and resident data for saving and restoring memories.

## Subfolders

- [Perception](Perception/) — Indexes observations and counts nearby pedestrians.
- [Motivation](Motivation/) — Updates needs, then adjusts emotions to the new levels.
- [BehaviorTrees](BehaviorTrees/) — Gives urgent situations priority over routine choices.
- [DecisionMaking](DecisionMaking/) — Scores activities, samples goals and durations, and tracks each commitment from its trigger to its outcome.
- [Planning](Planning/) — Finds the steps needed to achieve the goal, including prerequisites.
- [Social](Social/) — Evaluates conversation invitations and updates relationships.
- [Memory](Memory/) — Retains experiences and discoveries and tracks who knows about each event.

## Related folders

- [Residents](../Residents/) — Turns decisions into movement and interactions.
