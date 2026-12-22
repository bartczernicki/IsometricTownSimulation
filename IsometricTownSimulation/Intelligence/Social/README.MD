# Social

`IsometricTownSimulation.Intelligence.Social`

Residents decide whether to talk and remember how previous encounters went. Each person has their own view of the relationship.

## Main classes

- [ConversationPolicy](ConversationPolicy.cs) — Checks proximity, availability and cooldowns, then estimates each resident's chance of accepting an invitation.
- [RelationshipDynamics](RelationshipDynamics.cs) — Updates trust and affinity after encounters, applies decay and keeps each resident's contact list within 32 entries.

## Related folders

- [Intelligence](../) — Coordinates both residents' actions and records the outcome.
- [DecisionMaking](../DecisionMaking/) — Supplies the social acceptance calculation and samples conversation durations.
