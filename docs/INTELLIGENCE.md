# Cognitive society engine (.NET 11)

The [Intelligence folder](../IsometricTownSimulation/Intelligence/) contains the dependency-free, seeded cognitive simulation.
The engine and the public
[`IsometricTownSimulation.Transportation.Rail.TrainSchedule`](../IsometricTownSimulation/Transportation/Rail/TrainSchedule.cs)
API both use [`Events.Scheduled.Train`](../IsometricTownSimulation/Events/Scheduled/Train.cs)
for the physical train's timing.
It does **not** move meshes, navigate roads, change ownership, render, or invoke
an external service. The physical host supplies observations and consumes
intent. This is a procedural cognitive model, not a claim of human consciousness.

## Integration contract

[`TownSimulation`](../IsometricTownSimulation/TownSimulation.cs) coordinates the
physical simulation. [`Residents.Society`](../IsometricTownSimulation/Residents/Society.cs)
passes observations to `IntelligenceWorld` and turns the resulting intents
into physical actions. Each feature lives in the folder matching its namespace.
The [source guide](SIMULATION.md#implementation) maps these classes to their roles.

### Connected district and embodied residents

Production `TownSimulation` uses a 24-intersection grid with 96 sidewalk
corners and 94 parking bays, including two pump bays. The road network spans
94 × 133 world units (12,502 square units). The last block extends from Z = 66
to Z = 90. Downtown streets and the railway keep their previous locations.
[`TownLayout.Sites`](../IsometricTownSimulation/Layouts/TownLayout.cs) in
`IsometricTownSimulation.Layouts` supplies positions and facing directions to cognition, physical
entrances and the renderer. Doors connect to their own sidewalk block before
curb bays are allocated. A coincident doorstep and sidewalk share one node.

The six apartment courts retain their building IDs. The first four units in
each of the nine homes use the first 36 identities. The remaining tenants live
in the courts. Each room has its own visible pane, including side windows on
the cottages. The home ID plus the zero-based unit indexes that pane. The
number shown on a directory or story card is one-based.

Place and room IDs are stable across the layout change. On import, goals for
retained places use the new coordinates. Incidents beyond the compact district's
retained northern courtyard extent retain their original locations and historical information but
are marked resolved; any live response goals to them are cleared. The existing
bounded history retention policy still applies.

`ResidentAppearance` uses a separate derived random stream, so selecting a head,
body, leg or footwear style does not consume cognition randomness. The C# snapshot
supplies category, height, width and component indices; JavaScript composes and
animates those parts without choosing activities.

Residents who can change plans consider nearby food stops at 68% hunger.
At 90% hunger or fatigue, an urgent need can take precedence.
Residents must arrive, enter if required and finish the activity before receiving
its benefits. Books, bread and groceries have
bounded carrying lifetimes that persist with version-2 histories; missing fields
in older histories default to empty hands. Mail and schoolbooks are role/context
appropriate authoritative intents, not random renderer props.

Household return, bedtime, waking and departure vary with age, personality
and work hours. A running clock uses the walking and entrance controllers.
Selecting an hour directly can reconstruct a trip whose arrival was missed.
Active crossings and occupied vehicles keep their physical state. Changes to
weather, time and population also refresh paused snapshots without a time step.

Windows are instanced, with per-room color also applied to emissive radiance.
A lamp is lit only for an awake resident at home. In dry weather two residents
per court can spend the evening on the balconies. The directory, the window
picker and the resident inspector all use the same assignment.

Import `IsometricTownSimulation.Intelligence` for the engine and its resident models.
For `DecisionPolicy`, `DecisionRecord` and `DecisionTrace`, also import the
[`IsometricTownSimulation.Intelligence.DecisionMaking`](../IsometricTownSimulation/Intelligence/DecisionMaking/) namespace.

```csharp
var brain = new IntelligenceWorld(seed: 1946, capacity: 300, vehicleCapacity: 80, expanded: true);
brain.Configure("randomness", .5);
brain.Configure("sociability", 1);
brain.Configure("eventFrequency", 1);
brain.SetFocus(cameraX, cameraZ); // Optional camera-distance cognition LOD.

brain.Step(dt, elapsed, hour, configuredWeather, population, agentObservations, vehicleObservations);
AgentIntent intent = brain.GetIntent(residentId);
```

Required public members:

| Member | Meaning |
| --- | --- |
| `IntelligenceWorld(int seed = 1946, int capacity = 300, int vehicleCapacity = 80, bool expanded = false)` | Persistent identities; capacity 1–2000; requested vehicle capacity clamps to resident capacity. Production enables the expanded catalogue; standalone legacy fixtures retain their original catalogue. |
| `IReadOnlyList<ResidentIdentity> Residents` | Stable identities, independent of currently rendered population. |
| `IReadOnlyList<SemanticAffordance> Affordances` | Public places, private apartment beds/work stations, and dynamically discovered incident responses. |
| `IReadOnlyList<TownEvent> Events` | Bounded active and recently resolved incidents. |
| `IntelligenceMetrics Metrics` | Active observed residents, owners, cognition/planner/perception counters, conversations, reservations, bounded histories and incidents. |
| `double Elapsed` | Restored simulation clock; synchronize the physical host's clock on import. |
| `void Configure(string key, double value)` | `baseRecall` accepts 0–1 and `travelVariation` accepts 0–0.5. `randomness`, `sociability` and `eventFrequency` accept 0–3. Values are clamped. Unknown keys and nonfinite inputs throw. |
| `void Step(double dt, double elapsed, double hour, string weather, int population, IReadOnlyList<AgentObservation> agents, IReadOnlyList<VehicleObservation> vehicles)` | `dt` 0–60 seconds, monotonic elapsed, finite hour. Host normally uses its fixed simulation timestep. |
| `AgentIntent GetIntent(int id)` | Current physical request, not an asserted physical outcome. |
| `InspectorReport Inspect(int residentId, bool detailed = true)` | Resident story, with optional decision history, forecast, personality, needs, plans, relationships and memories. |
| `InspectorReport InspectVehicle(int vehicleId, bool detailed = true)` | Owner inspector plus ownership, observed transport stage, parking, breakdowns and incidents. The host appends the route and occupants. |
| `string ExportMemory()` / `void ImportMemory(string json)` | Source-generated, versioned, seed/capacity-checked JSON; invalid input throws `InvalidDataException`, atomically. |

Additional public members:

```csharp
void SetFocus(double x, double z);
double GetPerceptionRange(int id);
IReadOnlyList<ScheduleEntry> GetSchedule(int id);
IReadOnlyList<ChoiceEstimate> EvaluateChoices(int residentId);
DecisionRecord? GetCurrentDecision(int residentId);
IReadOnlyList<DecisionRecord> GetDecisionHistory(int residentId);
EligibilityTrace? GetEligibility(int residentId, long decisionId);
IReadOnlyList<DecisionTrace> GetDecisionTraces(int residentId);
bool RequestActivity(int residentId, string affordanceId, bool urgent = false);
bool OfferConversation(int initiatorId, int recipientId);
TownEvent NotifyEvent(string kind, string title, double x, double z,
                     double duration = 60, int? targetId = null);
void NotifyVehicleRepaired(int vehicleId);
void NotifyInterrupted(int residentId, string reason);
IntelligenceDebug Debug(string mode);
string? WeatherOverride { get; }
TrainSchedule Train { get; }
```

`RequestActivity` lets the host or player request an errand. Opening hours,
ownership, knowledge of incidents, capacity, tools, supplies and physical
navigation still apply. An urgent request can interrupt a personal commitment.
While a physical controller owns a duty, even urgent requests return `false`.
The caller can retry after the duty ends. `NotifyInterrupted` releases
reservations and both sides of a conversation. Use it for an unreachable
route, host-directed cancellation or physical actor retirement. Inactive
observations also release reservations and end reciprocal social commitments.

Observations are positional records:

```csharp
AgentObservation(int Id, double X, double Z, bool Active, bool Moving,
    bool Inside, int? VehicleId, string MotionState);
VehicleObservation(int Id, int OwnerId, double X, double Z, double Speed,
    bool Active, bool Parked, bool Broken, string State, double Yaw = 0);
```

`AgentIntent` exposes `Activity`, `Narrative`, `DestinationX`, `DestinationZ`,
`Travelling`, `Inside`, `WantsVehicle`, nullable `VehicleId`, `PartnerId` and
`AffordanceId`, `Gesture`, `CommitmentUntil`, and read-only `Plan`.
Optional appended fields `ActionProgress` (0–1) and nullable `MailboxIndex`
(0–5) expose authoritative performance. `delivering` at an actual mailbox
publishes progress only after observed arrival; completion publishes one frame
at progress 1 (with `Inside = false`) before returning to idle. The host may use
that completion edge to deposit a letter exactly once. Postal work at Maplewood
Post shows sorting. The scheduled carrier uses a separate `daypost` appointment
with a physical stop for each residential building. `TownLayout.MailBanks`
supplies the six court locations and facing directions to the renderer.
Planned actions contain `Name`, `AffordanceId`, `Preconditions`, `Effects`.
Destinations are actor stands/door approaches, not building centers.

The resident story shows the current activity, a named destination when a goal
exists and up to three recent memories, newest first. A vehicle uses its owner's
destination and memories. Full diagnostic sections remain available on demand.

```csharp
InspectorReport(string Id, string Name, string Occupation, string Behavior,
    string Reasoning, IReadOnlyList<InspectorSection> Sections,
    string? Destination = null, string[]? RecentMemories = null,
    string? StoryReason = null, string? HomeRoutine = null);
InspectorSection(string Title, IReadOnlyList<InspectorRow> Rows);
InspectorRow(string Label, string Value, double? Fraction = null);
```

Detailed reports expose `InspectorReport.CurrentDecision`, `DecisionHistory` and
`Forecast`. In the browser, read `currentDecision`, `decisionHistory` and
`forecast` on the result of `await maplewood.intelligence("person-0")`.
Sampled memory rows also expose `InspectorRow.Trace`.

An ordinary `detailed: false` request omits history, forecast and diagnostic
sections. The compact resident card calls
`town.Inspect("person-0", detailed: false, graph: true)`. This adds the latest
two records, only the winning candidate from each draw, and the same forecast
as the expanded graph. Use `detailed: true` to compare recorded alternatives.
When `HasEligibility` is true, the inspector requests the original Step 1 details
separately from the worker. Ongoing refreshes leave those results in place.

Related types include `Needs(Hunger, Fatigue, Social, Stimulation, Safety,
WorkObligation = .2, Comfort = .2)`, `Emotion(Valence, Arousal, Stress)`,
`ScheduleEntry`, `Relationship`, `MemoryEntry`, `KnownInformation`,
`ChoiceEstimate`, `UtilityBreakdown`, `DecisionTrace`, `Reservation`, `TrainSchedule`.
Needs are **deficits/pressures** in [0,1]: high `Comfort` means uncomfortable,
not high satisfaction. Valence ranges from -1 to 1.

## Identity, goals and behavior

* Original names and render roles match `TownSimulation.cs`: Arthur, Eleanor,
  Walter, Dorothy, Henry, Margaret, George, Ruth, Edward, Betty, Frank, Alice;
  newsboy/sweeper/mechanic/officer/gardener/seated/seated/hopscotch/chase/chase/
  dogowner/postal. Subsequent residents are walkers or occasional postal carriers.
* Render role is immutable presentation metadata, **not** an activity loop.
  All residents use the same cognition, including the original twelve.
  Original occupations have appropriate work gestures but compete with needs.
* Home and workplace are `SemanticAddress(Id, Name, X, Z)`. Each resident owns a
  distinct apartment unit/bed, even where many apartments share one entrance.
  Work stations are distinct semantic job slots, not hundreds of public chairs.
* At default capacities vehicle owners are resident IDs 80–159; vehicle IDs 0–79.
  Small populations allocate their available owners from the end of the resident
  list, safely clamping default vehicle capacity.
* Eleven independently sampled traits: Big Five plus patience, curiosity,
  punctuality, generosity, risk tolerance and habit. Each resident's SplitMix64
  stream is avalanche-derived from seed/identity. Adjacent IDs are **not** shifted
  copies of one random stream. The world's incident stream is separate.

[`NeedDynamics`](../IsometricTownSimulation/Intelligence/Motivation/NeedDynamics.cs)
updates seven needs each tick, including for inactive residents. Hunger and fatigue
accumulate. Extraversion and curiosity influence the need for company and novelty.
Work obligation grows during a scheduled shift and falls after completed work.
Safety and comfort respond to shelter, rain and local crowding.
[`EmotionDynamics`](../IsometricTownSimulation/Intelligence/Motivation/EmotionDynamics.cs)
uses the newly updated needs to adjust mood, arousal and stress.

Completion effects are executable catalogue data, not merely descriptions.
`SemanticAffordance.NeedDeltas` is a typed
`NeedDelta(Hunger = 0, Fatigue = 0, Social = 0, Stimulation = 0, Safety = 0,
WorkObligation = 0, Comfort = 0)`. Completion adds these deltas to all seven
current needs and clamps each result to [0,1]. Authored examples are bakery
hunger -0.55, pharmacy safety -0.4, and park-bench fatigue -0.35; they do **not**
inherit the different generic eat/shelter/rest reductions.

Unauthored activities and private apartments/jobs receive the existing
activity-wide defaults when the catalogue is built. For example, a private bed
still reduces fatigue by .5 and comfort deficit by .25. The
`UsesActivityDefaultEffects` flag identifies that fallback. `Effects` numeric
readouts are generated from the same typed deltas used by execution, and the
inspector's **Affordance effects** section shows the target, authored/default
source and executable readout. Descriptive non-need outcomes (supplies, letters,
incident repair) remain alongside the generated need effects.

Personal routines are seed-derived and job-specific rather than shared
7/9/18/22 loops. Bakery staff start early; bookshop staff later; diner, gas,
station, pharmacy and theater workers can have different day/evening shifts.
Original street occupations have their own work windows. Quarter-hour stagger
and duration variation come from each resident's seeded RNG. The market, diner,
hardware and Ott’s Bar owners have a private preparation hour before the public
opening. The owner of Ott’s Bar also stays past last call for cleanup until 3:30 AM.

The same `ScheduleEntry` work interval initializes private shift `Opens/Closes`,
scores scheduled work utility and governs continuously evolving work obligation.
Breakfast, social time and sleep are offset around that personal work interval.
`GetSchedule(int id)` returns the exact read-only routine used by the engine.
Schedules reconstruct deterministically from seed rather than copying one
uniform timetable into every identity.

Postal residents work at the actual Maplewood Post. Their private shift is
**work/sorting letters**; a separate delivery window encourages visits to real
mailboxes. Sorting never emits a delivery gesture or mailbox completion.

When a resident considers an activity, `IntelligenceWorld.ScoreActivities` checks
known destinations in [stable site ID order](../IsometricTownSimulation/Intelligence/Memory/Discoveries.cs).
[`ActivityEvaluation`](../IsometricTownSimulation/Intelligence/DecisionMaking/ActivityEvaluation.cs)
scores the candidates that survive Step 1. A preliminary commitment check
and a live preview use typical travel times and assume full recall.
Only an actual free choice or replan runs the following two checks.

1. **Recall** follows a Bernoulli distribution. For a known activity beyond
   18 units, `p = baseline + (1 − baseline) × familiarity`. The default baseline
   is 0.80. Familiarity is remembered visits divided by eight, capped at one.
   Four visits raise recall to 90%. A uniform draw below `p` passes. Nearby
   activities come to mind automatically. A certain outcome needs no draw.
2. **Travel time** follows a lognormal distribution. The usual estimate `m`
   is the mean. Variation `v` is the standard deviation divided by that mean,
   initially 0.20. With a standard normal draw `Z`, `σ = √ln(1 + v²)` and
   `t = m × exp(σ × Z − σ² / 2)`. Both the usual trip and the sampled trip
   must fit after reserving the activity duration and any required buffers
   or onward journey. Zero variation uses the usual time. A zero-length
   trip or a world without a travel estimator needs no draw.

The [sampler](../IsometricTownSimulation/Intelligence/DecisionMaking/EligibilitySampler.cs)
keys each draw by town seed, resident, decision ID, destination and condition.
Important activities such as work, assistance or an urgently needed meal skip
both draws. Hard rules still apply. The moving clock uses the sampled outbound
estimate in the time penalty. Holding the clock retains the elapsed goal limit
and distance costs. Walking and driving speeds stay unchanged.

If every activity that passed the hard rules drops out, the resident waits
until the next normal cycle. This records an `EligibilityWait` with no utility
scores or final draw. When no activity passes even the hard rules, the resident
remains idle without adding a decision.

Each score reflects current needs, personality, preferences, schedule,
travel distance, weather and familiarity. Work and delivery account for
`WorkObligation`, while shelter and rest account for `Comfort`. Completing an
activity slightly reinforces the resident’s preference for it.

[`DecisionPolicy`](../IsometricTownSimulation/Intelligence/DecisionMaking/DecisionPolicy.cs)
converts scores to probabilities using softmax. It subtracts the largest score
before exponentiation and uses a temperature of `0.12 + 0.75 * randomness`.
Fresh native worlds, browser towns and workers start at randomness `0.5`,
which gives a temperature of `0.495`. A standalone world restores the value
stored in a version 2 save. A hosted town reapplies its current settings
after loading, including any user override.
[`ActivitySelection`](../IsometricTownSimulation/Intelligence/DecisionMaking/ActivitySelection.cs)
assigns the probabilities and uses one draw from the resident’s seeded random
stream to pick a goal. Inspecting the probabilities or finding no candidates
consumes no draws. Setting randomness to zero still leaves a positive
temperature and allows variation in both choices and durations.

[`IntelligenceWorld.Decide`](../IsometricTownSimulation/Intelligence/IntelligenceWorld.cs)
checks these priorities in order and stops at the first one that applies.

1. Respond to a nearby emergency.
2. Honor a mutually accepted conversation.
3. Look for nearby food or urgent rest when allowed to change plans.
4. Continue the current plan unless reconsideration is warranted.
5. Invite a nearby resident to talk.
6. Select a goal using softmax and [plan its steps](../IsometricTownSimulation/Intelligence/Planning/GoapPlanner.cs).
7. Remain idle if nothing is eligible.

### Commitment priorities and travel

[`CommitmentPolicy`](../IsometricTownSimulation/Intelligence/DecisionMaking/CommitmentPolicy.cs)
classifies a commitment when the resident accepts it. `DecisionRecord.Priority`
describes the importance of the plan, while `DecisionType` records how it began.
Walking inherits the destination’s priority.

| Priority | How a plan can change |
| --- | --- |
| Flexible | A casual outing can give way to an invitation, nearby meal or stronger alternative after its initial commitment. |
| Important | Progress protects work, school, accepted appointments, conversations, assistance, food at 68% hunger and rest at 70% fatigue. An emergency, urgent competing need or fixed deadline can still take precedence. |
| Critical | Emergency responses and evacuations resist discretionary changes. Physical safety and the ability to complete the task still govern execution. |

The initial minimum for a chosen goal is `6 + 12 × conscientiousness + 8 × patience`
simulation seconds. Movement, a new travel stage and ordinary waits at crossings
or in traffic count as progress. After 20 seconds without progress, an important
trip can face a utility review once its minimum has elapsed. The usual review
requires an alternative to beat the goal by more than 1.4 utility points.
Reserved activity slots and active assistance have additional protection.

Residents skip the optional utility review while a flexible trip is making
progress with at most ten simulated seconds left, and once they arrive or
begin the activity. If the travel estimate is unavailable, the usual review
still applies. Urgent needs, emergency responses, shift changes, closures
and the 240-second time limit keep their existing priority.

An eligible volunteer prioritizes a known friend in a nearby vehicle incident.
The simulation looks up the observed vehicle’s owner and checks for at least
two conversations, trust of 0.25 and affinity of 0.20. Awareness, distance,
tools and response capacity still matter. A garage-managed tow keeps its own crew.

The [travel estimator](../IsometricTownSimulation/Transportation/TravelTimeEstimator.cs)
uses distance and travel mode to screen candidate trips. Once a journey starts,
it can use the sidewalk route or the remaining drive and walk. The host budgets
time for an activity and, on a moving clock, checks closing hours and travel
to the next known obligation. Household departures allow for the walk to school,
work or home. These are estimates. An unavailable destination ends the plan,
and the 240-second goal limit includes time spent at the venue. One simulation
second advances the moving town clock by one minute.

### Decisions within a routine

[`RoutineChoices`](../IsometricTownSimulation/Intelligence/RoutineChoices.cs)
receives a small set of alternatives after the physical controller checks
availability. Step 1 shows the prerequisites and what each alternative would
do. Every listed option is already known. Steps 2–5 use the same signed
utility points, configured temperature, softmax and ranked draw ranges as a
free activity.

| Opportunity | What the outcome changes |
| --- | --- |
| Work or school attendance | Ordinary vehicle commuters and pupils can take the usual departure, delay it by 30 town minutes or miss the session. A delay leaves the scheduled end unchanged. A late pupil keeps a desk. Rostered staff and emergency responders keep their duties. |
| Morning and evening at home | A full breakfast, early preparation and extra rest affect different needs. Reading, radio and quiet rest do the same in the evening. Bedtime and departure remain scheduled. |
| Mid-shift break | At work the resident can continue working, eat a packed lunch or rest. A break lasts up to 15 town minutes at the workplace. The tow operator can also use quiet time for an equipment check, lunch or rest while on call. |
| Garden and meal invitations | A nearby adult can decline. A volunteer takes an open vegetable row. A diner chooses between available indoor and outdoor seats. Rain removes the patio and cancels gardening. |
| After school | On a dry afternoon a pupil can visit the playground or go straight home. Rain sends everyone home. |

For attendance, let `W` be 0.45 × work pressure, plus 0.45 after a missed
session of the same kind. Let `C` be 0.15 × the planned trip in hours, capped
at two hours of travel, and `R` be 0.18 in rain or zero otherwise.
The three utility scores are

- **On time** = 1.28 + W + 0.68 × punctuality + 0.36 × conscientiousness − 0.44 × fatigue − R − C
- **Late** = 0.41 + W + 0.32 × (1 − punctuality) + 0.50 × fatigue − C
- **Absent** = −0.38 × conscientiousness + 0.72 × fatigue + R + 0.20 × need for comfort

These coefficients are simulation assumptions. The actual arrival still
depends on routing, traffic and interruptions. A school trip uses the
distance to the gate and the pupil’s brisk walking pace. A commuter uses the
lead time built into their work trip.

The draw is keyed to the town seed, resident ID, routine and day. The engine
stores the selected option and applies its effects once. A normal midnight
advances the day. Inspection, another schedule pass, a clock edit and a
save/reload all reuse the recorded answer. A routine can finish while an
earlier shift remains active. The forecast still refers to the active plan.

**View decision coverage** reads a snapshot for the current population on
request. A resident has made a choice if a free or routine draw offered at
least two options. Rules only means every recorded decision was a rule.
Single-option draws, accepted social interactions and eligibility waits have
separate counts. Counters persist independently of the visible graph. A
legacy save starts counting on upgrade and labels that shorter period.

### Reading a decision trace

Select a resident. **Decision journey** appears automatically, even with just
one plan. **Expand** and **Why this choice?** open at the current decision and
its forecast. Scroll up for older decisions. On wide screens the first row
reads left to right, the second right to left and so on. Narrow screens show
one column. **Decision 1** is the oldest retained decision. The number after
**#** is the permanent decision ID.

Select a numbered card to jump to the evidence below its row. **Back to card**
returns to that decision. **Recorded decision** lets you find a card by ID.
The selection stays pinned while the town runs. If a new decision arrives
while you are reading away from the live end, the graph holds your place.
Use **Live ↓** to jump to the latest decision or **Back to live** to resume
tracking a pinned history. **Refresh** retries a failed update or reloads
the selection.

Solid connections show recorded plans in order. Each sampled decision preserves
the winner’s original probability, its strongest rival and the combined probability of
the remaining alternatives. A replacement draw can show how the previous
destination’s probability changed. Its new probability is unknown if the candidate was
absent from the saved alternatives.

In [Mary Harris’s first recorded decision](../Tests/Fixtures/MaryHarris.json),
the diner and the market earned the same points for hunger, personality and
preference. Travel cost Mary 1.2587 points for the diner and 0.9357 for the
market. The market had a probability of 57.13% and the diner 29.75%.
Mary's recorded decision used the earlier destination ID order. Her **8.51%**
draw fell inside the diner's **0.28%–30.03%** range. She abandoned the diner
and reading room plans. Only her playground visit finished.

[Arthur Clark](../Tests/Fixtures/ArthurClark.json) interrupted his trip to
the newsstand when hunger reached 68.35%. The 68% food rule sent him to
the café without another draw. These fixtures retain the original behavior
even when a fresh run of the same seed produces different plans.

[`DecisionTimeline.Build(history)`](../IsometricTownSimulation/Intelligence/DecisionMaking/DecisionTimeline.cs)
orders up to 16 plans for one resident, including completed visits. It uses
[`DecisionJourney.Build(history, selectedId)`](../IsometricTownSimulation/Intelligence/DecisionMaking/DecisionJourney.cs)
to verify explicit replacement links. Ordinary successive choices carry no
claim that one displaced the other. Older steps can leave the history window.
Elapsed intervals use simulation seconds, independent of manual clock changes.

Open a resident’s **Agent Intelligence Inspector**. **Current decision** shows
what started the activity. **Continuing** explains the present phase and shows
the remaining commitment time in simulation seconds when there is a deadline.
**Remembered decisions** lists earlier decisions and their outcomes.

#### What might happen next?

Dashed branches on the live plan show the three most probable destinations
**if the resident finishes and is free to choose**. Expand the other choices
for the rest of the distribution. Known scheduled obligations appear separately.
The next actual commitment replaces these estimates, even if it came from a
rule or from outside the top three.

The [forecast](../IsometricTownSimulation/Intelligence/Forecast.cs) projects the
destination, time and needs at completion. For example, a walk to the diner
includes travel time and a meal’s effect on hunger. Once eating begins, the
estimate uses the actual remaining duration. Before arrival it uses the activity
baseline scaled by patience, with the same duration limits as execution.
It applies the hard rules, utility scoring and softmax, holding current knowledge,
weather and other residents’ reservations fixed. The forecast assumes full recall
and typical trip times. Train timing continues on
elapsed time even when the town clock is held.

`DecisionForecast.DecisionId` identifies the live commitment. `Candidates`
contains the entire ranked distribution. `Explanation` describes the estimate
or why one is unavailable, for example during a roadside inspection.
`EvaluateChoices` still evaluates the resident’s present situation for
diagnostics. Neither operation draws randomness or changes the resident’s plan.

#### Recorded evidence

Each sampled card shows the points contributed by the resident’s needs,
personality, plans and surroundings. Positive values add to the score.
Negative values, including travel costs, reduce it. The sum is **utility**.
An option with negative utility can still win.

Lower **temperatures** favor the highest-scoring option. Higher temperatures
make the probabilities more even. Step 3 shows the inputs to
`Temperature = 0.12 + (0.75 × Behavioral randomness)`.
The model fixes the minimum temperature at **0.12** and the multiplier at
**0.75**. The third number comes from the town setting at decision time.
With the default setting of **0.50**, the temperature is **0.495**.

Select **Configure Behavioral randomness** in Step 3 or its help to open
the slider under **Town controls → The Artificial Society**. Changes affect
future choices. **Back to decision** returns to the saved calculation.
To see how different settings affect the same choice, select **ⓘ** beside Temperature.
The **Recorded** row gives the setting, temperature and probability for this
decision. The other rows keep the original scores fixed and show what the
probability would have been at different settings.
When the saved history groups some scores together, only the original probabilities
are available.

Hover over an **ⓘ** or focus it with the keyboard for a definition. Click,
tap or press Enter for an explanation using the decision’s recorded values.
Press Escape or select **Got it** to return to the same place.

Select a sampled decision to see its five steps and recorded values. The Utility,
Weight and Probability formulas use the activity name from the decision heading.
Step 4 names the option with the highest utility across all eligible activities.
Changing **Compare with** in Step 2 only changes the side-by-side comparison.

| Step | Calculation |
| --- | --- |
| 1 · Gather Eligible Activities (resident name) | Eligible = passes hard rules AND comes to mind AND fits the available travel time. Protected activities need only the hard rules. |
| 2 · Calculate Utility (activity name) | Utility (activity name) = sum of all positive and negative points. |
| 3 · Calculate Temperature (Town Configuration) | Temperature = 0.12 + (0.75 × Behavioral randomness). |
| 4 · Calculate Probability (activity name) | Weight (activity name) = exp((utility − highest utility) ÷ temperature). Total weight = sum of weights for all eligible options. Probability (activity name) = weight ÷ total weight. |
| 5 · Perform Random Draw (From all Calculated Probabilities) | Range start = sum of earlier probabilities. Range end = range start + probability. The first range that reaches the draw wins. |

In Step 4, the vertical bar in `P(Eat at Zofia’s Diner | Utility Scores, Temperature)`
means **given**. Given the utility scores of Mary Harris’s six eligible activities
and a temperature of **0.495**, the probability of choosing the diner was **29.75%**.

Equations show extra digits for probabilities near zero or one. For example,
Mary’s reading room calculation uses **0.00342%** where the table shows **<0.01%**.
Rule-based choices show their trigger and requirements. Conversations show both draws.

[`GetCurrentDecision`](../IsometricTownSimulation/Intelligence/Decisions.cs)
returns the active [record](../IsometricTownSimulation/Intelligence/DecisionMaking/DecisionRecord.cs)
or `null`. `GetDecisionHistory` merges the latest 16 records across all types,
newest first. The current plan remains available even when routine decisions
follow it. The type tells you how the activity began. A shift can win a
softmax draw or start because the schedule requires it.

| Decision type | Evidence |
| --- | --- |
| `ProbabilisticChoice` | `ProbabilisticTrace` holds the scored alternatives, draw and winning interval. |
| `RoutineChoice` | `RoutineDraw.Trace` holds the complete selection. `Selection` reads the trace for either kind of draw. |
| `EligibilityWait` | Step 1 records why every remaining option dropped out. This decision completes immediately. |
| `ScheduledObligation` | The trigger identifies the obligation and its scheduled hours when available. |
| `ReactiveDecision` | A change in conditions prompted a response, such as moving indoors in the rain. |
| `SocialDecision` | `SocialEvidence` links both partners and preserves the two invitation draws. |
| `AssignedActivity` | The trigger explains an accepted errand or assigned duty. |
| `EmergencyOverride` | The trigger identifies the emergency and any eligibility conditions. |

`ContinuedCommitment` appears in `Commitment.Type`. Keeping a plan or refreshing
a duty preserves its original type and decision ID. Each commitment starts
**Pending** and records its final time and reason when **Completed**,
**Interrupted** or **Abandoned**. A replacement can link to the displaced
decision through `InterruptedDecisionId`. IDs are unique across the town and
survive reloads.

For a sampled choice, compare the selected destination with the most probable
alternative. Use **Compare with** to change the second column.

Step 4 calculates each probability. Step 5 lays the options out from highest
to lowest probability, starting at 0%. Match the numbers and colors on the bar
to the table below it. The Step 5 arrow and the Step 1 recall and travel
pointers replay their recorded draws every 5.5 seconds. Replays consume
no randomness. **Pause animation** in Step 1 holds both pointers on their
results. Step 5 has a separate control. With reduced motion enabled, all
pointers stay on their results automatically.

For example, the first three options in a decision might have these ranges.

| Option | Probability | Draw range |
| --- | ---: | ---: |
| Maple Court · 2, apartment 33 | 35.34% | 0%–35.34% |
| Corner Newsstand | 31.13% | 35.34%–66.47% |
| Bijou Theatre | 17.47% | 66.47%–83.94% |

A draw of **50%** picks Corner Newsstand. **79.27%** picks Bijou Theatre.
The remaining options share the rest of the bar up to 100%. The simulation
uses full precision. A range marked **≈** starts and ends at the same
displayed percentage after rounding.

Each [utility breakdown](../IsometricTownSimulation/Intelligence/DecisionMaking/UtilityBreakdown.cs)
records signed points as the scorer evaluates the activity. Need rows include
any additional motivation at that site. Personality includes the direct trait
terms. Schedule includes punctuality, familiarity includes habit and travel
cost includes patience and any extra walking penalty. Weather, assistance and
destination rows cover the remaining adjustments. For flexible activities the
moving town clock also costs 0.03 travel points per estimated town minute beyond
the first 25. Holding the clock leaves the ordinary distance cost in place.
The live forecast uses the same calculation. Distance is the original
straight-line distance. Displayed contributions are rounded individually.
The sampler uses the original full-precision score and arithmetic order.

Every nonempty softmax draw creates one [decision trace](../IsometricTownSimulation/Intelligence/DecisionMaking/DecisionTrace.cs).
`FreeChoice` begins with no goal. `Replanning` follows a decision to give up
an existing goal during the same decision cycle. Looking at choices,
keeping a commitment, accepting an assignment or responding directly to an
emergency produces no softmax draw.

The sampler ranks all eligible choices by descending probability and breaks
exact ties by ordinal destination ID. It adds the probabilities in this order
until the running total reaches the draw. Zero belongs to the first interval,
an exact boundary goes to the earlier candidate, and the last interval ends
at 100%. The trace records the winning interval and the winner's one-based
`DrawRank` before trimming the history to the winner and up to 11 of the most
probable remaining choices. Gray sections show the combined probability of omitted
options at their original positions, even if a rare winner splits the group.

Earlier decisions have no `DrawRank`. They keep the original destination ID
order, draw, winner and interval. When an older record lacks some scores,
only its winning interval is certain. The graph groups the space on either
side in gray. New draws in a restored town use the ranked order, so a given
seed can lead to different future plans than it did in the earlier version.

```csharp
foreach (var trace in brain.GetDecisionTraces(residentId))
{
    var winner = trace.SelectedCandidate;
    Console.WriteLine($"#{trace.DecisionId} {winner.DisplayName} ({winner.Probability:0.00%}) " +
        $"draw {trace.RandomDraw:0.00%} in {trace.IntervalStart:0.00%}–{trace.IntervalEnd:0.00%} · {trace.Outcome}");
}
```

`GetDecisionTraces` returns only recorded softmax draws, newest first.
Even a failed start retains its draw and the reason the goal was abandoned.

## GOAP and physical execution

Uniform-cost graph search uses bitset facts, prerequisite checks, add/remove
effects, a priority queue and best-cost visited states. It plans a normal visit
as `Navigate goal → Perform activity`. Assistance without tools plans:

1. `Navigate supply` at Harris Hardware;
2. `Acquire tools` (requires observed arrival and actual indoor entry);
3. `Navigate goal` (requires tools);
4. `Perform assist` (requires observed arrival and tools).

Hardware and service station employees start with tools in the expanded town.
Completing a purchase at Harris Hardware also provides a kit. An informed,
equipped neighbor on foot within 18 units of a breakdown can volunteer for
an available slot. The helper still needs to reach the roadside stand and
finish the timed repair. Graph search skips the supply stop for equipped helpers.

The executor tracks the current GOAP action across decision cycles. Navigation
requires observed distance under 1.25 units **and** `Moving == false`.
An already-authoritative `Inside` observation at the same indoor target also
proves arrival, even when the last entry-animation frame still reports
`Moving == true`. Cognition preserves the interior intent rather than ordering
an exit/re-entry loop; it does not infer arrival from elapsed time.
An interior activity requests `Inside = true` on observed arrival and waits for
observed `Inside` before starting its dwell. Completion sets `Inside = false`.
Host entry/exit animation remains authoritative.

When the clock runs, the town schedules work trips for eligible sedan and bicycle
owners. The owner walks to the vehicle, parks at the destination, walks to the
workplace and returns for the same vehicle after the shift. Departure times
account for the trip and the worker’s individual shift. A held hour still allows
ordinary errands.

For a distant discretionary goal (>35 units), an owner may request an active car in good repair.

`Walk to vehicle → Board vehicle → Drive / park → Exit vehicle → Walk last leg`

* `WantsVehicle` remains true and destination stays the **final goal stand** even
  during the walk to the car. The host resolves the car's safe curbside approach.
* Boarding requires a parked, stationary car nearby, but only observed
  `AgentObservation.VehicleId` can advance to driving.
* Driving does not finish from elapsed time or merely approaching the goal.
  After observed ride motion, `Parked` and speed below .15 allow exit intent at
  **any completed bay**, including bays more than 35 units from the goal. A newly
  boarded stationary car is not mistaken for completed parking.
* `WantsVehicle = false` requests exit; only observed removal of `VehicleId`
  advances to the last walking leg. An authoritative occupant-to-null transition
  after a ride also advances directly, even if the host disembarked before an
  engine exit intent. Per-goal ride history suppresses reboarding for the entire
  final walk; a subsequent new goal can independently choose transport again.
* Ownership mismatches and missing vehicle observations do not assert success.
  A broken occupied vehicle waits for host-confirmed physical repair/exit.

The semi-Markov timing comes from sampling how long a resident stays in an
activity. For an ordinary visit, the performance timer starts after observed
arrival. [`ActivityDuration`](../IsometricTownSimulation/Intelligence/DecisionMaking/ActivityDuration.cs)
uses two seeded draws and the Box–Muller transform to sample a lognormal
duration scaled by the activity’s baseline and the resident’s patience.
It clamps the result to 3–180 simulation seconds. The slide and swing apply
tighter limits of 6–12 and 9–17 seconds respectively.

## Places, discovery and reservations

The original downtown includes 18 building, home and landmark destinations,
six mailboxes, eight resting stands and separate diner patio and platform activities.
The expanded society adds the school district and six apartment courts. The
following coordinates are the positions residents use to approach each site.

| ID | Stand X,Z | Activity / capacity |
| --- | --- | --- |
| barber | -28.05,-13 | groom / 2 |
| pharmacy | -28.05,-3 | shelter / 4 |
| bakery | -28.05,7 | Rose's Bakery: eat / 4 |
| hardware | -6.933,-26.9 | Harris Hardware: shop and tool acquisition / 5 |
| books | 3.067,-26.9 | read / 3 |
| post | 13.067,-26.9 | Maplewood Post: post a letter / 4 |
| police | 13,37.1 | Maplewood Police Station, public desk / 2 |
| diner | -.5,34.9 | Zofia's Diner, indoor meals / 8 |
| cafe | -9,35.65 | Zofia's patio, meals and drinks / 6 |
| theater | -33,37.85 | cultural stimulation / 16 |
| gas | 33,33.4 | shop / 3 (door is 33,32.7) |
| station | -33,-27.95 | station entrance: explore / 8 |
| platform | -33,-47.5 | outdoor railway platform: explore / 12 |
| station-wait | -33,-47.5 | Two sheltered benches / 4 |
| home-0, home-1, home-2 | 28.12,-10; 28.12,10; 33,-28.12 | shared shelter entrance / 8 each |
| fountain, clock | 5,4; -7,-9 | view/explore / 8,6 (meshes are 2,1.5 and -7,-6) |
| gazebo, newsstand | 12,-9; -12,26.8 | socialize, read / 8,3 |
| bench-0…5 | -6,5.75; 7,6.75; 7,-6.75; -8,10.75; 10.75,2; -10.75,2 | rest / 2 each |
| mailbox-0…5 | 25.1,-7.35; 25.1,10.45; 25.1,-30.05; -8.2,-26.15; 12,37.9; -27.9,12.95 | postal delivery / 1 each |
| school | 7.5,60.9 | Kamila Elementary School, indoor reading / 24 |
| market | -7.5,60.9 | Parker’s Fresh Market, eat / 12 |
| library | -4.4,71.1 | Carnegie Reading Room, read / 12 |
| cooperative | 0,71.1 | Sunrise Farmers’ Cooperative, eat / 8 |
| hall | 4.4,71.1 | Iza’s Playground, outdoor socializing / 12 |
| play | 4.4,71.1 | Children’s swing, slide and sandbox / 4 |
| memorial | 13,71.1 | Victory Rose Garden, explore / 12 |
| bench-6, bench-7 | -6.5,97.7 and 6.5,102.3 | North garden, rest / 2 each |
| home-3…8 | ±28.05 at Z 74.3, 54.5 and 100 | Maple Court and Elm Court, shelter / 48 each |
| tavern | -8,84.9 | Ott’s Bar, 5 PM–2 AM / 12 |
| press | 6,84.9 | Maplewood Daily News, 4 AM–2 PM / 5 |
| studio | -62,71.1 | Maplewood Dance Studio, 2–3 PM / 6 |
| firehouse | -55,60.9 | Two engines and four firefighters |

The outer streets enclose 15,762 square units. The blocks at X ±77 connect
to Z 43 and 66, bringing the network to 128 sidewalk corners and 92 parking
bays. The tunnel portals are at X ±100. New junctions follow the original
28 in the graph, preserving existing junction IDs.
The garden path and its benches use the coordinates in `TownLayout.Garden`
for navigation and drawing. An off-network pedestrian can reconnect only
along a segment clear of the court buildings and garden beds.

The playground retains the former hall's `hall` ID so existing social goals
remain valid. Kamila Elementary reserves 24 desks for pupils and has two teaching
positions. The former general store's employees work at the market. Imports
retire obsolete `general` appointments and reservations, and retain knowledge
of the site under its new `police` ID.

Downtown `PlaceId` values use the rendered `place-N` IDs. Added sites retain their
district IDs. Private beds point to the home building, and
`ResidentIdentity.Home.Id` identifies the apartment unit.
Render correspondence is exactly: `place-0` barber, 1 pharmacy, 2 bakery,
3 hardware, 4 books, 5 post, 6 police station and jail, 7 theater, 8 diner (also patio café),
9 gas, 10 Anderson home, 11 Bennett home, 12 Wilson home, 13 station (also
platform), 14 fountain, 15 clock, 16 gazebo, 17 newsstand, 18–23 mailboxes.
The physical host tracks each indoor visit at its actual entrance and advances
a reversible aisle progress value. The renderer maps `room/<place ID>` and
the worker or visitor role to a local path and furniture position. Opening a
cutaway only changes visibility. Ott’s Bar and press retain their own
station and service rules. The three cottages use four individual room slots
each. The other six buildings each use 32 one-bedroom and 16 two-bedroom
apartments. Layout variations derive from seed, building and unit, leaving
resident IDs and saved addresses intact.

The six park benches retain semantic `bench-N` IDs. Their mesh centers are
(-6,5), (7,6), (7,-6), (-8,10), (10,2) and (-10,2). Each reservation selects
an individual stand or seat from `TownLayout.ActivitySlots`. The walker uses
its approach node before taking the final step. The renderer receives an
interaction pose only after arrival. Physical slots are reacquired on reload.

The adjoining lawn has two spots each for `catch` and `hopscotch`. Children
can wait up to 45 simulated seconds for a partner. Both must physically arrive
before they start a 20-second game of catch or two nine-second hopscotch turns.
Both players use one clock. Only a completed round grants social and stimulation
benefits. Rain, closing or losing a partner ends the round. A newsstand visit
supplies a carried newspaper, which unfolds during a bench reading activity.

The station dispatcher offers one occupied motor vehicle at a time a stop
at Miller’s. Both pump bays use the parking reservation system. An arriving
driver stays aboard while the mechanic walks from the shop to the pump.
The meter advances during 13 simulated seconds of attended service. If the
shop closes or the attendant cannot come within 40 seconds of arrival, the
driver continues toward the original destination. A cooldown spaces out
visits. There is no fuel inventory or fuel level in the save format.

Postal stations are available only to postal occupations. Apartment `bed-N` and
work station `shift-N` are available only to resident N. Shops have real opening
hours; home/park/station activities can remain open around the clock.

Discovery starts with home, work and a few civic anchors. Residents discover
public affordances within 18 units; incident responses require locally witnessed
or socially learned incident information. Private apartments are never discovered
as somebody else's free bed.

`SemanticAffordance` exposes `Id`, `Name`, `PlaceId`, `Activity`, `X`, `Z`,
`Capacity`, actual `Occupancy`, `Available`, baseline `Duration`, descriptive
`Preconditions`/`Effects`, and read-only `Reservations` (`ResidentId`, `Until`).
Reservations count travelling residents; occupancy counts arrived performance
and supply acquisition. Closed/full/incompatible offers are not selected.
Reservations renew only while execution remains valid; inactivity, closure,
timeout, completion and interruption release them. Supply acquisition separately
reserves shop capacity rather than silently bypassing a full store.

## Social society and information

[`SpatialHash`](../IsometricTownSimulation/Intelligence/Perception/SpatialHash.cs)
groups nearby pedestrians in eight-unit cells.
[`ConversationPolicy`](../IsometricTownSimulation/Intelligence/Social/ConversationPolicy.cs)
checks that both residents are active, outside, on foot and within three units.
A protected goal, current conversation or pair cooldown prevents a new commitment.
Acceptance depends on extraversion, agreeableness, social pressure, stress,
fatigue and prior trust. The world draws for the initiator first. If they
hesitate, they keep a private memory and wait six simulation seconds before
trying again. They can still receive invitations. The other resident's random
stream, memory and cooldowns stay unchanged.

Only a spoken invitation prompts a draw from the recipient. A refusal gives
the pair a six-second cooldown and can lead to a grievance. Hesitation and
refusal stay in social memory. Acceptance gives each partner a decision ID
and both share an `InteractionId` and deadline. Each record shows willingness,
acceptance probability and both draws. Greeting and talking share one decision
per partner.

Accepted partners first perform a real C# **greeting** phase (1.8 seconds for
introductions, 1.2 when both recognize prior meetings). The intent exposes
`Activity == "greeting"` and `Gesture == "greeting"` before `conversation/talking`.
Prior relationships produce explicit recognition narratives and persisted
greeting episodes. Information exchange begins when the greeting progresses to
talking, not at the initial invitation.

On completion, [`RelationshipDynamics`](../IsometricTownSimulation/Intelligence/Social/RelationshipDynamics.cs)
increases trust and affinity on both sides. Each resident gets a mood boost,
social relief, a memory of the conversation and a 25–60 second pair cooldown. Separation,
inactivity or emergency interruption clears both partners without manufacturing
a completed interaction. Completed gatherings of four or more nearby neighbors
can spawn a new gathering incident with a cascade cooldown.

Residents learn about rain and train arrivals town-wide. Other events require
witnessing the incident within 18 units or hearing about it in a conversation.
[`KnowledgeSharing`](../IsometricTownSimulation/Intelligence/Memory/KnowledgeSharing.cs)
passes on up to three active incidents in descending confidence order.
Resolved events stay in memory without taking up those three slots. Recipients
record who told them, when they learned it and 90% of the source's confidence.
`KnownBy` counts residents who currently remember the event. Learning the same
story again cannot inflate that count, and forgetting it reduces the count.

## Cascading events and host obligations

`TownEvent` exposes `Id`, `Kind`, `Title`, `X`, `Z`, `Started`, `Expires`,
nullable `TargetId`, `Resolved`, `KnownBy`, and explicit `Resolution`.
Kinds include `breakdown`, `congestion`, `gathering`, `rain`, `train`, `emergency`,
`fight` and `arrest`.

The bulletin combines physical incidents from
[`IsometricTownSimulation.Events.Random`](../IsometricTownSimulation/Events/Random/)
with scenes from [`IsometricTownSimulation.Events.Scheduled`](../IsometricTownSimulation/Events/Scheduled/).
[`SaturdayProgram`](../IsometricTownSimulation/Events/Scheduled/SaturdayProgram.cs)
tracks active time windows and provides the 16 entries that the bulletin reads
through `TownSimulation.Saturday`.
The [schedule guide](#saturday-schedule-and-live-events) maps each scene and recurring activity to its class.

Ott’s Bar stays open past midnight. New guests can take vacated seats even
while the clock is held. The press, ticket queue, night clerk and band use
the same residents and walk network as ordinary errands. An appointment
reserves the resident. Only time spent at the destination can generate a
memory of that activity. The mail clerk
follows the train's existing platform phase. The four animals follow separate
paths in `Snapshot.Strays` and use the laundry shelter during rain.

The two gates on the market road feed the existing junction graph. Two
through cars and three supply trucks share the local drivers’ collision
and reservation rules. Their separate IDs 80–84 keep the owned fleet and
saved identities stable. `Snapshot.Visitors` carries the active entries,
including each supplier’s walk, remaining cargo and the owner’s progress
toward the door. A separate random stream assigns one to four crates when
each truck departs. A handoff reduces the remaining count by one. A missing
visitor list clears the previous frame. The delivery bulletin follows the
real unloading interval. Holding a preparation hour allows a single delivery
per site. The road traffic slider must be above zero.

Moving the clock slider rebuilds the selected hour without spending simulation
time. Commuters keep their own vehicles. Those already on shift get a safe
space near work if available. Rewinding before a shift restores parking near
home. People in a crossing or vehicle finish that movement first. A clock edit
clears old delivery runs and dispatches suppliers due at the new hour. From
6 AM to 10 PM, a through car resumes on a clear block or enters at its gate.
Normal arrivals then follow the day or night timetable. These changes apply
when paused and when holding the hour as well as on a running clock.

Pepper follows resident 10 using a separate position, heading and distance
counter in `Snapshot.Pepper`. The dog can investigate a fixed tree or hydrant
on the owner's side of the street. The owner waits through a sniff and a
brief stop, then resumes walking. The cooldown counts only time spent walking.
The renderer uses distance traveled for the dog's paw cycle.

Ott’s Bar keeps all 12 places available until 2 AM. On a running clock
counter patrons linger after 1 AM, and diners and dancers join the final
rounds. At closing, the guests still inside leave in pairs starting three
seconds apart. The bulletin gives that crowd one event at the entrance,
separate from the piano show and the owner’s cleanup. The 2 AM shortcut
stages adult guests without changing whether the clock runs, crediting
service, or interrupting live crossings or vehicle trips. Selecting the
scene again while the clock is held does not restart it.

A seeded draw selects 50–90% of eligible guests, rounded within the
integer bounds where possible. Half, rounded by the same seed for odd
crowds, get sick once, recover and walk to a different reserved sidewalk
spot. They sleep for two to five elapsed town hours, sit up and walk home.
Up to five sleepers share the sidewalk without blocking its walking lane.
Only observed three-round departures can be stopped by patrol, and neither
staged departures nor the severe group are eligible. The usual held-hour
counter service and ordinary three-round walks still run before closing.

On arriving home, the severe group uses the normal household sleep pose and
dark room until the town clock reaches noon. Arriving after noon does not
start another sleep. A pause freezes the walks and both kinds of recovery;
with the calendar held at 2 AM, only the sidewalk timer can finish. Clock
jumps, reload and population changes can retire temporary appointments.
The first splash creates one independent pavement mark in
`Snapshot.GroundMarks`, fading after 3½ elapsed town hours and disappearing
at four. Outdoor sleep uses the existing activity pose and pooled letters,
not a separate worker snapshot field.

The 10 AM outing in `Recess` starts at the classroom. Each pupil gets
one town hour of play after reaching the playground. Children leave in small
groups and adjust their pace to classmates on the same path. The bulletin follows the
group back past 11 AM. Rain ends outdoor play. `Band` uses each musician’s
route and walking pace to schedule departures for the 4–5 PM performance.
Lunch at noon and dinner at 6 PM each have an hour of guest turnover.

`Disputes.cs` tracks refusals between stressed adults with little mutual
goodwill. A grievance can escalate while both are still nearby. The
town-wide cooldown lasts 120 simulation seconds and the pair’s cooldown lasts
one town day. [`PoliceDispatch`](../IsometricTownSimulation/Services/Police/PoliceDispatch.cs)
assigns officers 3 and 12 from 7 AM to 7 PM and
officer 14 overnight. The department reserves vehicle 1 for dispatch and
closing patrols. Its historical ownership index is retained for saved towns.
From 2 to 2:30 AM, `Events/Random/Arrest.cs` checks whether the patrol is close
enough to stop a walker who completed three drinks. A clock change alone
cannot trigger an arrest.

`Events/Random/Fight.cs` checks both participants' eligibility and reserves space
on the pavement before announcing the fight. Up to
eight bystanders gather around them, keeping a path clear for the officer.
The daytime beat officer can interrupt a fight before the wagon arrives.
A free wagon answers immediately, diverting an empty patrol at a legal turn.
When either officer gets there, both participants are detained and the crowd
disperses. If the fight lasts 30 town minutes, one participant stays down
for another 30. The officer waits for recovery before transport.

Custody starts when the officer and passengers enter the station. The optional
save register stores release times in elapsed simulation seconds. Fighters
serve four town hours and intoxicated walkers serve two, then leave on foot.
Reloading restores booked residents and retires unfinished physical calls.

The **Town Events** bulletin reads `TownSimulation.GetIncidents()`. Each
`SocietyIncident` contains `Id`, `Kind`, `TargetId`, `Resolved`, `Resolution`,
`Started`, `Expires`, `Title`, `X`, `Z` and `KnownBy`. The browser console exposes
the same rows through `await maplewood.incidents()`. Live incidents and everyday
activities travel in `Snapshot.Moments`. The worker sends changes to this list,
and the renderer projects the current actor positions each frame. The overlay
limits the view to six bubbles on desktop and three on phones. It groups nearby
moments and reserves offscreen indicators for incidents.

The bulletin and bubbles share `PauseForMoment`. The simulation owner checks
the ID against current activity, resolves the location and pauses in one
command. A stale visit leaves the clock and camera alone. Closing a paused
card leaves the clock stopped until the user resumes. The event propagation
lens displays active event markers and links
between sources and recipients.

The random trigger probability per step is
`1 - exp(-dt * eventFrequency / 30)` while fewer than eight incidents are active.
At 1× this yields a mean interval of about 30 simulated seconds under that
condition. A daytime draw below 0.38 tries a vehicle fault, with a gathering
as fallback. A draw from 0.38 up to 0.52 creates a fallen-cargo call. From
0.52 up to 0.66 nothing starts. At 0.66 and above the town proposes a gathering.
The standalone planner can also escalate a breakdown to a smoke emergency. Frequency zero stops
random triggers and optional cascades. It still allows scheduled train arrivals,
observed congestion, configured rain and newly observed vehicle faults.

Only automatic responses to generated fallen-cargo calls use the following
rules. They apply to emergency interruptions, sampled choices and forecasts.
An equipped volunteer can respond immediately. After four elapsed seconds
without a volunteer, someone can take the job via Harris Hardware if the shop
is open and the trip there plus four seconds for pickup fits before closing.
Both travel legs, pickup, 16 seconds of work and a five-second arrival buffer
must fit before expiry. Holding the clock freezes store hours while the call
continues to age. A second volunteer must already have tools and can join only
while the first still needs them. Finishing the work releases both claims.

In the physical town, `Events/Random/Gatherings.cs` invites three or four neighbors
to walk to distinct positions. Only an assembled group creates an incident. Its 60
seconds begin at assembly. Participants alternate speaking and listening,
exchange news and remember the group. Failed assemblies release their
participants without announcing a gathering.

In `Events/Random/Breakdowns.cs`, `FaultPriority` admits a breakdown only on a
recoverable road segment with room for the driver to step out, a staffed
wrecker and a free bay. [`VehicleRecovery`](../IsometricTownSimulation/Transportation/Recovery/VehicleRecovery.cs)
reserves that bay through collection.
The driver checks the hood and continues on foot. One truck serves the two
bays in turn. The disabled car follows the truck’s route at a fixed tow
distance, and both footprints must clear the next move. After delivery,
five hours of fixed simulation steps advance the repair even at a held hour.
Only the owner can collect the car. The incident follows the vehicle until
it clears the door, when `CompleteGarageRepair` records the mechanic’s help.
The ordinary roadside action and smoke escalation are disabled for these
jobs so a bystander cannot end the tow early.

The following roadside rules apply to the standalone planner and generic
emergencies.
An active `Broken` observation may also introduce a previously unknown breakdown.

`VehicleObservation.Yaw` uses the physical host's heading (forward
`sin(yaw), cos(yaw)`). The incident remains at the motor's actual location; its
response affordance follows the latest observed vehicle pose at a reachable
same-side **sidewalk stand outside the body**. Horizontal/vertical lane offsets
of 1.65 and parked offsets of 6.6 map to sidewalk offsets of 5.1 from the nearest
road center. Thus a car at z=49.6 beside road z=43 is attended from z=48.1, not
from inside the car. Intersection corners and footprint clearance are respected.
Standalone breakdowns last 240 seconds and emergencies 180 seconds, allowing tools
and actual walking; the default 60-second notification duration expands to these
values for motor assistance. Explicit custom durations remain bounded by 3600
seconds. Assistance still requires observed arrival and sampled performance.

Assistance resolves an incident only after GOAP supplies, physical arrival and
sampled performance. Repairing a cascaded engine emergency also resolves its
related breakdown. Owner trust/memory records assistance. Self-repair retains its
repair episode without creating an invalid self relationship. The host then
clears the physical motor fault; `NotifyVehicleRepaired` allows the reverse confirmation.
Breakdown expiry explicitly reports a roadside-service fallback and never
silently changes a physical car.

Congestion requires a middle car with a leader and follower, each two to nine
units away on the same directed lane. All three need a driver and an active
trip. Each must wait at least eight seconds on an unsignaled lane, or through
a complete green on a signal approach. The camera targets the middle car.
When the chain breaks the host retires the event, including during population
changes. Parking maneuvers and parking bays are excluded from random faults.
The control panel supplies `clear`, `cloudy`, `windy` or `rain` to `Step`.
Windy keeps outdoor activities open. Gusts and street debris use the same
simulation clock as the residents. Quality settings change the number of
leaves and branches drawn. Selecting Rain creates one live bulletin entry
and sets `WeatherOverride` to `"rain"`. A dry choice resolves that event
immediately, even during a pause. Resuming a saved town restores the selected
weather. Past showers remain in resident memories.

The engine announces an arrival only when
`Transportation.Rail.TrainSchedule.Sample(elapsed).State` transitions into
`Phase.AtPlatform`. In each 120-second cycle of elapsed simulation time, the train
reaches the platform at second 42 and departs at second 65. Moving the town clock
leaves this cycle unchanged. The `platform` activity is available only during
the stop. Passengers can still wait at the station or explore it at other times.

Residents learn the way to the platform when they discover the station entrance
or its benches, hear an arrival announcement or learn the news in conversation.
All visits use the same platform capacity. During the 45 seconds before arrival,
nearby residents give extra weight to waiting at the benches. Direct paths link
the benches to the platform. Once the train stops, residents weigh the time left
before departure against the estimated walk and two seconds to settle in.
They still choose voluntarily and keep existing commitments. The arrival
announcement expires when the train departs.

`IntelligenceWorld.Train` exposes an [`Intelligence.TrainSchedule`](../IsometricTownSimulation/Intelligence/TrainSchedule.cs)
record with the legacy nominal `NextHour` and platform presence in `Arriving`.
The same physical schedule supplies the departure time (`Until`) and next arrival (`NextElapsed`).

## Persistence, bounds and determinism

Version **2** JSON uses `IntelligenceJsonContext`, a source-generated
`System.Text.Json` context with unknown-property rejection. Engine serialization
does not need reflection, dynamic types, unsafe casts, dependencies or services.
It persists the seed/capacities/clock/configuration, resident/world RNG states,
seven needs, emotion, preferences, episodes, relationships, information,
discovery, cooldowns and recent events. Saved goal metadata is also available.

Generated cargo events include `isFallenCargo: true`. Older version 2 saves
load with unmarked emergencies retaining their original behavior. Builds
that predate this field reject saves containing it.

Import validates the entire payload in an isolated same-seed registry before
mutating the live world. Wrong version/seed/capacity, malformed JSON, duplicate or
invalid identities, nonfinite/out-of-range needs, invalid relationships,
unreciprocal social state and overbooked reservations fail explicitly.

**Navigation is not restored as a physical fact.** Import drops transient
reservations, partners, boarding, indoor state, hesitation delays and performance
timers. Saved goals replan from the next active physical observation and
currently held tools. Older version 2 saves can contain a temporary train
response. Import maps that destination to the platform, where the usual
availability and capacity checks apply.

Resumable goals keep their decision IDs and recorded priorities. Older records
without a priority keep that field empty. Forecasts are recomputed from live
observations and never saved. Reload marks discarded conversations
and physical duties **Interrupted** and unavailable goals **Abandoned**.
The inspector shows summaries for older version 2 decisions that lack a
recorded draw.

The host restores both `brain.Elapsed` and the saved hour, clears its motion
remainder and rebuilds the corresponding scene. A fresh town started through
the in-town **Simulation Seed** control keeps the current hour and settings.
Resuming a saved town uses that town's own hour and settings.
Re-export may differ in transient fields.
Durable memories survive the round trip. Identical restored worlds and fresh
observations replay deterministically.

Each resident keeps up to 64 learning episodes. The graph independently keeps
the last 16 free draws, each with up to 12 scored alternatives. While a draw
is also in learning memory the two share one record. After decay or eviction
the evidence is saved in `ArchivedDecisions`. A second list holds up to 16
routine choices, rules, social decisions and waits. Inspection merges both
lists by decision ID and shows the newest 16 overall. An older active plan
is tracked separately until it closes.

[EligibilityArchive](../IsometricTownSimulation/Intelligence/Memory/EligibilityArchive.cs)
stores each decision’s settings, destination labels, first failed rule and
full-precision draw values separately from the scored candidates. A saved
resident can therefore explain more than 12 activities in Step 1. Earlier
histories without these checks show only what was recorded. Large snapshots
pack the resident array as individually bounded gzip blocks in `packedResidents`
to keep the version 2 JSON within the 32-million-character limit.

Each resident keeps up to 32 relationships and 32 information beliefs. The town
allows 16 simultaneous incidents and retains 48. Episodes decay on a 600-second
scale and trust and affinity decay over 7200 seconds. Stale relationships expire.
Information expires after 1200 seconds or incident retirement. Resolved event
retirement removes stale semantic discovery/information but keeps bounded
historical episodes. These are elapsed-time model constants, not wall-clock time.

### Browser saves and seed changes

Each [saved town](STARTUP-MENU.md#resuming-or-deleting-a-town) has its own
IndexedDB record for this origin, even when several towns share a seed.
Revision checks prevent an older tab from overwriting a newer save or
recreating a deleted town. The browser saves after roughly 30 simulated
seconds, when the tab is hidden and before switching towns or returning to
the main menu. Each save records weather, event frequency, speed, pause state
and **Let the day unfold** alongside the town's setup and memories.
Hidden time does not advance the town. Saving a worker-owned world passes
JSON through JavaScript directly to storage, avoiding a second trip through
Blazor. A legacy localStorage history is removed only after the IndexedDB
transaction completes.

A failed write leaves the town open with **Retry save**. Failed reads and
imports protect the original history against writes. When the requested
seed already has a history, the user can [choose a save or start a separate
town](STARTUP-MENU.md#changing-seeds-in-town). The host replaces the scene
only after saving the outgoing town and preparing the new snapshot and models.

## Performance and diagnostics

The town starts with one dedicated .NET worker. When no valid cached result
exists, the browser tests one, two and four total workers during real advances.
The score is the median cost per simulated second across three windows, including
owner work, helper wait, serialization and decoding. Additional workers must
reduce cost by more than 12%. The preferred count is cached for up to seven
days for the same reported core count. Users can choose 1–8 manually.

A single owner commits physical and cognitive state in fixed order. Its spatial
indexes use direct cell lookups inside the town and retain a sparse fallback
outside it. With one worker it checks each nearby pedestrian pair once and
credits both people; riders receive a count but do not add to the crowd. With
helpers, it partitions crowding queries over immutable coordinate and flag
triples. Both paths count up to nine eligible neighbors within four units,
including the subject when eligible. The renderer computes each visible
resident's gesture target at most once per snapshot. It interpolates toward
that target between updates, leaving helper queues available for crowding.
Direct `MessageChannel` links avoid relaying work through the renderer when
supported. Pool changes discard stale responses. Failed helpers fall back to
local crowding. Owner startup failure uses the main thread. A
running owner failure stops updates and prompts a reload.

Each owner, including the main-thread fallback, sends a full first
[`Snapshot`](../IsometricTownSimulation/Snapshots/Snapshot.cs) with static layout,
appearance, ownership and apartment metadata. `Snapshot.Neighbors` holds
[`ResidentPose`](../IsometricTownSimulation/Residents/ResidentPose.cs) entries.
Both the full snapshot and [compact worker updates](../IsometricTownSimulation/Workers/WorkerSnapshots.cs)
use the JSON key `neighbors`. Subsequent ordered JSON packets contain full-precision
motion and state for every resident and vehicle, the train and clock, plus room
flags only when changed. The decoder validates sequence and roster lengths.
[`Diagnostics.Lens`](../IsometricTownSimulation/Diagnostics/Lens.cs) builds the
selected overlay and caches the navigation view for that town.
[`Workers.WorkerDebugCache`](../IsometricTownSimulation/Workers/WorkerDebugCache.cs)
reuses the current overlay for up to half a simulated second. A mode change,
explicit invalidation or a signal change in traffic mode triggers an earlier
refresh. An omitted debug overlay means reuse the last one. Explicit null clears it.
Each seed has a separate encoder and decoder. A failed seed change resumes
the previous stream at its original sequence. The native snapshot API and
saved memory format still return complete data.

Route queries use a lower bound on cumulative distance. A look-ahead query
cannot move a car's current sample. Lane successors preserve construction
order, and each search observes its own congestion counts. Walkers can
share a route because each has a separate slice of the nodes left to visit.
The renderer uses that same slice for the navigation overlay.

Each mind caches its discoveries in ordinal order until membership changes.
[`MemoryRetention`](../IsometricTownSimulation/Intelligence/Memory/MemoryRetention.cs)
keeps the changing salience beside each episode. The inspector and saved towns
receive the current values in a snapshot, so later decay leaves earlier reports intact.
The world reuses numeric storage while scoring a choice and copies the
probabilities into the decision record. Identical generated intentions are
reused without changing retained intentions or the identity of host assignments.
Event changes invalidate the active count and rain summary immediately so
later residents see the change.

One outstanding request at a time targets roughly ten updates per real second
independently of rendering. The physical step stays at 50 simulated milliseconds.
Pausing stops periodic advances while allowing settings refreshes and camera
movement. Auto render detail adapts graphics to frame times. Full and Efficient
are manual choices. The first shower tests GPU rain acceleration against CPU
animation. WebGPU only affects rain. Unavailable or lost devices use the CPU.

The owner reuses read-only views, physical spatial buckets and unchanged
apartment poses. Releasing a goal checks the goal and its tool prerequisite
instead of scanning every place for every inactive resident. The owner computes
rain and emotion blending once per step and indexes active breakdowns once for
all vehicles. Crowding uses a capped count without allocating a query iterator.

Use `maplewood.diagnostics()` for FPS, elapsed time and worker status.
`await maplewood.lifeMetrics()` includes cumulative advance time, helper wait,
serialization, decode time and packet sizes. Advance time already includes
helper wait. `maplewood.helperMetrics()` reports direct helper jobs and aggregate
compute time. Compare differences across the same workload and distinguish
simulation pace from rendered FPS.

Courtesy movement validates each short escape segment against current vehicle
bodies. It does not demand monotonically increasing distance from a padded
vehicle: a safe route around a bumper can briefly reduce that distance.
Admitted street crossings still finish before any courtesy interruption.

Needs and physical GOAP execution update each host step; expensive cognition is
staggered by resident ID (.8–1.4 seconds nearby, 2.5 in cars, 3.5 indoors).
Optional camera focus reduces distant cognition to 2.5 or 5 seconds without
freezing needs or physical observation/commitment checks. Inactive residents
retain identity/needs/memory but do not plan. Perception uses neighboring spatial
hash cells rather than all-pairs conversation searches.

`Debug` modes are `social`, `perception`, `occupancy`, `intent`, `events` and
`propagation`. Results are typed points, resident-ID links and notes suitable for
host overlays. They contain actual perceived neighbors, reservations,
relationships, intentions and information provenance. Navigation/road traffic
diagnostics belong to the physical host.

Exact overlay DTO contract:

```csharp
IntelligenceDebug(string Mode, IReadOnlyList<DebugPoint> Points,
    IReadOnlyList<DebugLink> Links, IReadOnlyList<string> Notes);
DebugPoint(string Id, double X, double Z, string Label);
DebugLink(int FromId, int ToId, double Strength, string Kind);
```

`social` links run between numeric **resident** IDs (relationship/conversation).
`propagation` links run from source resident to recipient resident, with incident
ID in `Kind` and confidence in `Strength`; event points use event IDs and real
coordinates. Resolve resident endpoints against current physical observations,
not intent destinations. `SetFocus(double x, double z)` uses camera/target world
coordinates, not pixel coordinates.
`GetPerceptionRange(int id)` returns **8 units** for an observed active outdoor
pedestrian without a vehicle and **0** otherwise. Debug perception includes only
those actors. Conversation admission is within **3 units**; public affordance
discovery and local incident witnessing are separate **18-unit** ranges.
Camera-distance LOD changes cognition cadence, not these radii.

### Saturday schedule and live events

[`DailySchedule`](../IsometricTownSimulation/Activities/DailySchedule.cs)
coordinates temporary assignments as the clock advances or jumps.
[`Workdays`](../IsometricTownSimulation/Employment/Workdays.cs) manages shifts,
[`Commutes`](../IsometricTownSimulation/Transportation/Commuting/Commutes.cs)
handles travel to and from work, and [`Homes`](../IsometricTownSimulation/Housing/Homes.cs)
manages sleep routines. The classes in
`IsometricTownSimulation.Events.Scheduled` share behavior across related entries.

| Scheduled classes | Responsibility |
| --- | --- |
| [`School`](../IsometricTownSimulation/Events/Scheduled/School.cs), [`Recess`](../IsometricTownSimulation/Events/Scheduled/Recess.cs) | The morning walk, class attendance, the playground outing and dismissal |
| [`Meals`](../IsometricTownSimulation/Events/Scheduled/Meals.cs), [`Deliveries`](../IsometricTownSimulation/Events/Scheduled/Deliveries.cs) | Lunch and dinner service, and the three supply runs to the market, diner and bar |
| [`VictoryGarden`](../IsometricTownSimulation/Events/Scheduled/VictoryGarden.cs), [`Band`](../IsometricTownSimulation/Events/Scheduled/Band.cs) | Weather permitting, gardening at Maple Court and the concert in the square |
| [`FirstEdition`](../IsometricTownSimulation/Events/Scheduled/FirstEdition.cs), [`DanceClass`](../IsometricTownSimulation/Events/Scheduled/DanceClass.cs), [`BijouTheater`](../IsometricTownSimulation/Events/Scheduled/BijouTheater.cs) | Newspaper production, the afternoon swing class and evening cinema admissions |
| [`Nightlife`](../IsometricTownSimulation/Events/Scheduled/Nightlife.cs), [`LastCall`](../IsometricTownSimulation/Events/Scheduled/LastCall.cs), [`Strays`](../IsometricTownSimulation/Events/Scheduled/Strays.cs) | Bar service and music, the closing crowd and the overnight gathering in the wash yard |
| [`ShopHours`](../IsometricTownSimulation/Events/Scheduled/ShopHours.cs), [`Mail`](../IsometricTownSimulation/Events/Scheduled/Mail.cs) | Shopkeepers opening and closing businesses, the daytime mail route and the night clerk’s platform duty |
| [`Train`](../IsometricTownSimulation/Events/Scheduled/Train.cs), [`Fountain`](../IsometricTownSimulation/Events/Scheduled/Fountain.cs) | The train’s repeating journey and the hourly water display |

The fountain starts when the clock crosses an hour or jumps to an exact hour.
It runs once for eight seconds of elapsed simulation time, even if the hour
stays fixed. Pausing freezes the display. On clock transitions the browser asks
C# whether to start or cancel the display. Three.js animates the spray between
updates and holds the jets steady for reduced motion.

The town processes clock boundaries before releasing expired assignments so
pupils in class can be dismissed through the same door. When the day cycle runs,
shopkeepers, musicians and lunch guests can start their journeys ahead of time. Staff
come from each workplace. Escorts meet pupils at pavement nodes, then pace
the group between crossings. The regular walking controller still owns
crossings and doorways. Lunch guests reserve real seats or indoor service
through the normal activity planner. Time changes, staff availability and
weather can interrupt a scene.

Group announcements join the bulletin and live moments with a stable ID per
occurrence. They do not consume random incident capacity or spread as news.
The browser charges each displayed ID individually for unpaused time and
retires it after 15 seconds. The owner validates every visit against current
activity and resolves the subject again before pausing. Temporary assignments
are reconstructed from the clock when a town is loaded.

### Native and browser checks

```sh
dotnet run --project Tests/TownChecks.csproj -c Release -- --intelligence
dotnet run --project Tests/TownChecks.csproj -c Release -- --decision-lifecycle
dotnet run --project Tests/TownChecks.csproj -c Release -- --decision-journey
dotnet run --project Tests/TownChecks.csproj -c Release -- --commitments
dotnet run --project Tests/TownChecks.csproj -c Release -- --cargo
dotnet run --project Tests/TownChecks.csproj -c Release -- --forecast
dotnet run --project Tests/TownChecks.csproj -c Release -- --decision-days
dotnet run --project Tests/TownChecks.csproj -c Release -- --decision-capacity
dotnet run --project Tests/TownChecks.csproj -c Release -- --station
dotnet run --project Tests/TownChecks.csproj -c Release -- --incidents
dotnet run --project Tests/TownChecks.csproj -c Release -- --saturday
```

`--intelligence` covers seeded decisions, needs, reservations, transport,
social commitments, information retention, persistence, camera-distance
updates and the town bulletin. It also tests train stops and fountain timing
across midnight, clock changes and held hours. It checks that three resolved stories cannot
block fresh news, that evicted information updates informed counts, and that
an inactive resident can return without a duplicate reservation.

`--decision-lifecycle` checks decision types, read-only previews, continuing
duties, linked conversations, emergency interruptions, history limits and reloads.

`--commitments` exercises priority and interruption rules. `--cargo` checks
event probabilities, volunteer admission, completion and reloads. `--forecast`
checks projected needs, venue hours, train timing, compact and detailed reports,
worker serialization and the next real draw. `--decision-journey` checks the
recorded examples, replacement links, ranked intervals, probability totals and deterministic replay.

`--decision-days` runs one day each for seeds 1946–1950. Append a single seed
to inspect just that run. Rates use resolved decisions as the denominator.
Pending plans are counted separately. Replans and timeouts are subsets of
abandoned plans. Compare both rates and counts when tuning commitment rules.

`--decision-capacity` fills all 64 episode slots for each of 300 residents,
including 16 sampled decisions with 12 candidates each. It adds 16 scheduled
decisions, conversations and waits per resident, then checks that all 9,600
decisions, 57,600 utility breakdowns and 330,000 Step 1 results survive a save and reload within the 32-million-character
limit. It also verifies the order of the latest 16 decisions across both histories.

`--station` runs seeds 1946 and 2046 for 1,200 simulated seconds each at a
fixed 2 PM with 300 residents, 80 vehicles and randomness 0.5. It samples the
full list at each new decision, including candidates beyond the 12 saved in
history. The baseline included the platform in 153 of 10,804 decisions.
The check requires at least twice that share and actual platform occupancy
during at least one of the 20 stops. A second count includes people waiting
on benches. Both counts exclude residents who have only reserved a spot.

`--incidents` runs seed 2046 at 240 residents, 60 vehicles and frequency 3 for
1,000 simulated seconds, then stops new calls and allows up to 800 more seconds
for collection. It checks every breakdown against the vehicle state and
a matching `Completed assist` memory for that incident before expiry.
It verifies the memory at resolution because a long run may later evict it.
It also checks for an actual owner outside a stationary vehicle during a
hood inspection and a subsequent return to the same vehicle.

`--tow` checks two booked bays through dispatch, hook-up and owner collection.
It verifies road and building clearance, door timing, the five-hour repair
at a fixed hour, paused time changes and recovery from a density change.

`--workers` checks serial and parallel parity, owner fallback, packet sizes,
precision and overlay reuse. `--allocation` measures 1,000 physical steps.
`--replay` hashes snapshots and saved cognition for both seeds. See the
[browser harness](TESTING.md#browser) for desktop and touch runs, worker
transport, interaction fixtures and performance comparisons.

### Physical host, rendering boundary and model limits

The engine provides intent and model state. `TownSimulation` supplies C# walking
and directed-lane A*, personality-based IDM, physical hull clearance, parking
allocation, and actual owner-linked boarding/driving/parking/exiting.
Parking maneuvers reserve their swept-body corridors together with the final
intersection exit. Departures whose corridor overlaps the first stop also claim
that movement atomically. Final-stop detection distinguishes actual stop
instances on circuits that revisit a junction. Unclaimed parked drivers do not
stop passing traffic, and tight bays avoid overshooting toward their neighbors.
Centimeter-close parking arrivals complete at their last collision-safe pose,
without a position/yaw snap or a collision exemption.
Corridors use exact swept-body SAT on constant-yaw route segments, rather than
sampled future poses. Pavement detours avoid stationary cars. Already trapped
roadway residents may use a body-safe curb refuge, rechecked at every step.
An obstructed admitted crosser can return safely to its original curb while
retaining crossing protection until arriving. Refuges require accepted movement
to the actual endpoint, not a proximity snap. Blocked doorway exits retreat
inside before retrying.
Blazor provides controls and inspectors; local Three.js modules perform picking
and render the authoritative poses and gestures, not autonomous decisions.
Road nodes 9, 10, 5 and 6 have suspended signals with phase offsets of
0, 11, 12 and 23 seconds. A 46-second cycle gives each axis 18 seconds
of green, 3 of amber and 2 of all-red clearance. WALK permits admission
parallel to green. Pedestrians still in the road on DONT WALK run at 135%
of their walking speed. `RemovedCrossings` omits the same four outer arms
in both the walking graph and the painted stripes. School crossings remain.

A car needs a green for new admission at signals. At other clear approaches
drivers can enter without stopping. The simulation compares the remaining
path of each pedestrian with the swept vehicle footprint through the turn. Drivers can share the junction
when their remaining paths are disjoint. Each vehicle retains its own grant
until it clears the junction. The most recent grant sets the pedestrian
interval. Cars accelerating away from a hold get 25% more acceleration for
the first six units of travel, with the same cruising speed and braking limits.

Two independent clocks in `Events/Random/Incidents.cs` schedule apartment fires and
pedestrian accidents, each averaging one per day at 1×. A due collision
requires an eligible adult in a moving vehicle’s path. A missed yield only
affects that pair. Contact stops the vehicle and starts the pedestrian’s
flight, slide, 30-minute daze and recovery. The walker retains the crossing
route. At 0× neither clock runs, and active incidents can still finish.

A random fire needs an occupied apartment. A player can also start a fire
in a vacant building. `Events/Random/Fire.cs` assigns evacuation routes, balcony
calls and outdoor gathering spots. The engine and ladder
truck use IDs 85 and 86 and follow the road graph. The two-hour suppression
timer starts when both crews reach the scene and water begins flowing.
`Snapshot.Fire` includes the affected unit, trucks and rescue timing.
Closing the incident releases tenants, then both trucks drive back.

The navigation lens uses the directed lanes and sidewalk graph. Traffic samples
the next 28 units of each active route. Activity and occupancy markers refer to
the same seats, entrances and bays used by the simulation. The renderer batches
the markings as depth-tested ground geometry and keeps the selected actor's
halo aligned with its interpolated position. Disabled lenses send no geometry.
The `--society` regression runs for 900 simulated seconds at 300 residents and
80 vehicles per seed. Seed 1946 starts at 15:30 with normal event frequency.
Seed 2046 starts at 14:00 with random events disabled. Both require unchanged-goal
arrivals during the final 300 seconds, a three-minute congestion budget and no
unfinished two-minute wait at the end. `--neighborhood` covers district bounds,
appearance, purchases, carrying and reload, crossings, outdoor playground visits,
school and market entrances, and apartment occupancy, sleep and lighting.

Visiting a social venue can ease loneliness. Only accepted outdoor conversations
strengthen social ties and spread news. Tools are reusable prerequisites.
Emergency assistance is a procedural activity. Apartment units and work
stations represent destinations, with windows indicating occupancy. The town
uses no external dialogue or decision service.
