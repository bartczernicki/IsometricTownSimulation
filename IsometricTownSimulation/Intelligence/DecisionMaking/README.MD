# DecisionMaking

`IsometricTownSimulation.Intelligence.DecisionMaking`

Activity probabilities change with a resident’s needs and surroundings. There is no fixed transition matrix. The simulation uses semi-Markov timing by sampling a duration when an activity starts, so two residents can spend different amounts of time at the same café.

## Main classes

- [ActivityEvaluation](ActivityEvaluation.cs) — Combines needs, schedule, travel distance, weather and past visits into an estimate for each eligible destination. Nearby residents favor station benches in the 45 seconds before a train arrives. During a stop they consider how much time they would have left after walking to the platform.
- [DecisionPolicy](DecisionPolicy.cs) — Calculates base utility, converts scores to probabilities with softmax and estimates social acceptance.
- [UtilityContributions](UtilityContributions.cs) — Records each signed term as the scorer evaluates it. [UtilityBreakdown](UtilityBreakdown.cs) groups those points by factor for comparison.
- [ActivitySelection](ActivitySelection.cs) — Converts temporary [scores](ActivityScore.cs) to probabilities and checks when to reconsider a goal. [SampledChoice](SampledChoice.cs) holds the winner, actual draw and winning interval before sorting.
- [DecisionRecord](DecisionRecord.cs) — Identifies the original [decision type](DecisionType.cs), [trigger](DecisionTrigger.cs), evidence and [outcome](DecisionOutcome.cs). [CommitmentStatus](CommitmentStatus.cs) explains the current phase and any remaining commitment time.
- [DecisionLifecycle](DecisionLifecycle.cs) — Keeps one ID as a commitment progresses and links a replacement to the decision it displaced. [DecisionHistory](DecisionHistory.cs) merges rule-based records with sampled choices for inspection.
- [DecisionTrace](DecisionTrace.cs) — Preserves the [source](DecisionSource.cs), candidates and [sampling evidence](DecisionEvidence.cs) for one softmax draw. `IntelligenceWorld.GetDecisionTraces(residentId)` returns these draws newest first.
- [ActivityDuration](ActivityDuration.cs) — Uses the Box–Muller transform to sample a lognormal duration based on the activity’s baseline and the resident’s patience. The result is clamped to 3–180 simulation seconds.

## Related folders

- [Planning](../Planning/) — Determines the steps required to reach the selected goal.
- [Intelligence](../) — Checks eligibility, reserves a destination and executes the plan.
