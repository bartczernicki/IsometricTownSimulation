# BehaviorTrees

`IsometricTownSimulation.Intelligence.BehaviorTrees`

[IntelligenceWorld](../IntelligenceWorld.cs) uses a reactive behavior tree to decide what needs a resident’s attention. Each evaluation starts at the highest priority, so an emergency can interrupt a routine errand.

- [BehaviorNode](BehaviorNode.cs) defines a step. A [BehaviorLeaf](BehaviorLeaf.cs) runs a condition or action and returns a [BehaviorStatus](BehaviorStatus.cs).
- [ReactiveSelector](ReactiveSelector.cs) tries alternatives until one succeeds or is running.
- [ReactiveSequence](ReactiveSequence.cs) advances to the next step only when the current one succeeds.
