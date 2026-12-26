# DecisionMaking

`IsometricTownSimulation.Intelligence.DecisionMaking`

Activity probabilities change with a resident’s needs and surroundings. There is no fixed transition matrix. The simulation uses semi-Markov timing by sampling a duration when an activity starts, so two residents can spend different amounts of time at the same café.

## Main classes

- [EligibilitySampler](EligibilitySampler.cs) checks recall and travel time for flexible activities. [EligibilityTrace](EligibilityTrace.cs) preserves the settings, hard rule failures and draws behind Step 1.
- [ActivityEvaluation](ActivityEvaluation.cs) — Combines needs, schedule, travel distance, weather and past visits into an estimate for each eligible destination. Nearby residents favor station benches in the 45 seconds before a train arrives. During a stop they consider how much time they would have left after walking to the platform.
- [DecisionPolicy](DecisionPolicy.cs) — Calculates base utility, converts scores to probabilities with softmax and estimates social acceptance.
- [UtilityContributions](UtilityContributions.cs) — Records each signed term as the scorer evaluates it. [UtilityBreakdown](UtilityBreakdown.cs) groups those points by factor for comparison.
- [ActivitySelection](ActivitySelection.cs) — Converts temporary [scores](ActivityScore.cs) to probabilities and checks when to reconsider a goal. [SampledChoice](SampledChoice.cs) holds the winner, actual draw and winning interval before sorting.
- [DecisionRecord](DecisionRecord.cs) — Identifies the original [decision type](DecisionType.cs), [priority](DecisionPriority.cs), [trigger](DecisionTrigger.cs), evidence and [outcome](DecisionOutcome.cs). [CommitmentStatus](CommitmentStatus.cs) describes the phase, protection, travel estimate and progress.
- [CommitmentPolicy](CommitmentPolicy.cs) — Classifies plans as Flexible, Important or Critical. The [travel checks](../Travel.cs) account for progress, closing times and upcoming obligations.
- [DecisionLifecycle](DecisionLifecycle.cs) — Keeps one ID as a commitment progresses and links a replacement to the decision it displaced. [DecisionHistory](DecisionHistory.cs) merges rule-based records with sampled choices for inspection.
- [DecisionTimeline](DecisionTimeline.cs) — Orders recorded plans for the live graph, including single decisions and completed visits. [DecisionJourney](DecisionJourney.cs) verifies replacement links. [DecisionTransition](DecisionTransition.cs) explains a change of plan and [DecisionBranches](DecisionBranches.cs) groups the alternatives to one draw.
- [DecisionForecast](DecisionForecast.cs) — Holds the ranked [candidates](ForecastCandidate.cs) for the next free choice. The [projection](../Forecast.cs) estimates time, position and needs after the current plan succeeds, without drawing randomness or adding to history.
- [DecisionTrace](DecisionTrace.cs) — Preserves the [source](DecisionSource.cs), candidates and [sampling evidence](DecisionEvidence.cs) for one softmax draw. `IntelligenceWorld.GetDecisionTraces(residentId)` returns these draws newest first.
- [ActivityDuration](ActivityDuration.cs) — Samples a lognormal duration scaled by the resident’s patience. Travel planning and forecasts use a deterministic estimate with the same activity limits.

## Related folders

- [Planning](../Planning/) — Determines the steps required to reach the selected goal.
- [Intelligence](../) — Checks eligibility, reserves a destination and executes the plan.
