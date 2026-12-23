# DecisionMaking

`IsometricTownSimulation.Intelligence.DecisionMaking`

Activity probabilities change with a resident’s needs and surroundings. There is no fixed transition matrix. The simulation uses semi-Markov timing by sampling a duration when an activity starts, so two residents can spend different amounts of time at the same café.

## Main classes

- [ActivityEvaluation](ActivityEvaluation.cs) — Combines needs, schedule, travel distance, weather and past visits into an estimate for each eligible destination. Nearby residents favor station benches in the 45 seconds before a train arrives. During a stop they consider how much time they would have left after walking to the platform.
- [DecisionPolicy](DecisionPolicy.cs) — Calculates base utility, converts scores to probabilities with softmax and estimates social acceptance.
- [ActivitySelection](ActivitySelection.cs) — Assigns probabilities, checks when to reconsider a goal, and uses one seeded draw to choose among eligible activities.
- [ActivityDuration](ActivityDuration.cs) — Uses the Box–Muller transform to sample a lognormal duration based on the activity’s baseline and the resident’s patience. The result is clamped to 3–180 simulation seconds.

## Related folders

- [Planning](../Planning/) — Determines the steps required to reach the selected goal.
- [Intelligence](../) — Checks eligibility, reserves a destination and executes the plan.
