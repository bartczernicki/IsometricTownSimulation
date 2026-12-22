# Planning

`IsometricTownSimulation.Intelligence.Planning`

After [DecisionMaking](../DecisionMaking/) selects a goal, [GoapPlanner](GoapPlanner.cs) uses goal-oriented action planning (GOAP) to find the lowest-cost sequence of actions. A resident who needs tools for a repair must collect them before heading to the repair site.

- [Facts](Facts.cs) tracks what is true at each step.
- [Operator](Operator.cs) describes an available action, its prerequisites, effects and cost.
- [SearchNode](SearchNode.cs) records a candidate state and the path used to reach it.

The planner returns [PlannedAction](../PlannedAction.cs) records for [IntelligenceWorld](../IntelligenceWorld.cs) to execute.
