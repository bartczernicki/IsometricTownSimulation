# Memory

`IsometricTownSimulation.Intelligence.Memory`

Each [Mind](../IntelligenceWorld.Mind.cs) remembers places, experiences and local news.

- [Discoveries](Discoveries.cs) keeps known destination IDs sorted for reproducible choices and saves. Discovering the station entrance or benches also reveals the platform.
- [MemoryRetention](MemoryRetention.cs) fades older memories, estimates familiarity from completed visits and keeps up to 64 episodes, including at most 16 sampled decisions. Each draw retains the winner and up to 11 other candidates. **Other** combines omitted probabilities. An active draw stays available even if its episode expires.
- [DecisionHistory](../DecisionMaking/DecisionHistory.cs) stores up to 16 rule-based and social decisions separately so they never displace experiences used for learning.
- [EligibilityArchive](EligibilityArchive.cs) saves Step 1 outcomes with shared destination labels. [MemorySnapshot](MemorySnapshot.cs) packs large resident histories into bounded gzip blocks.
- [DecisionValidation](DecisionValidation.cs) checks decision records, sampling evidence and pending goals before import. Older version 2 histories keep their original summaries.
- [KnowledgeSharing](KnowledgeSharing.cs) tracks up to 32 events per resident. A conversation passes on up to three active stories, starting with the most reliable. Train news points listeners to the same platform they can discover on foot.

[Persistence](../Persistence.cs) converts the live state to and from [ResidentMemory](../ResidentMemory.cs) when saving or restoring a town.
