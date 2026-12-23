# Social

`IsometricTownSimulation.Intelligence.Social`

Residents decide whether to talk and remember how previous encounters went. Each person has their own view of the relationship.

## Main classes

- [ConversationPolicy](ConversationPolicy.cs) — Checks proximity and availability, then samples the initiator's willingness to speak before the recipient's response.
- [InvitationOutcome](InvitationOutcome.cs) — Distinguishes an ineligible encounter, hesitation, a decline and acceptance. Hesitation creates a private memory and delays outgoing invitations for six seconds. The resident can still accept an invitation. Only a recipient's refusal can lead to a grievance.
- [RelationshipDynamics](RelationshipDynamics.cs) — Updates trust and affinity after encounters, applies decay and keeps each resident's contact list within 32 entries.

## Related folders

- [Intelligence](../) — Coordinates both residents' actions and records the outcome.
- [DecisionMaking](../DecisionMaking/) — Supplies the social acceptance calculation and samples conversation durations.
