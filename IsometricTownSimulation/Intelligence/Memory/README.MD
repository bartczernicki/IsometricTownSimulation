# Memory

`IsometricTownSimulation.Intelligence.Memory`

Each [Mind](../IntelligenceWorld.Mind.cs) remembers places, experiences and local news.

- [Discoveries](Discoveries.cs) keeps known destination IDs sorted for reproducible choices and saves. Discovering the station entrance or benches also reveals the platform.
- [MemoryRetention](MemoryRetention.cs) keeps up to 64 episodes, including at most 16 decisions. It fades memories over time and estimates familiarity from completed visits.
- [KnowledgeSharing](KnowledgeSharing.cs) tracks up to 32 events per resident. A conversation passes on up to three active stories, starting with the most reliable. Train news points listeners to the same platform they can discover on foot.

[Persistence](../Persistence.cs) converts the live state to and from [ResidentMemory](../ResidentMemory.cs) when saving or restoring a town.
