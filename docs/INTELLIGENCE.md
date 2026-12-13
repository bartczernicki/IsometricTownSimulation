# Cognitive society engine (.NET 11)

`Simulation/Intelligence/*.cs` is a dependency-free, seeded cognitive simulation.
It consumes the repository's shared `Americana.Simulation.TrainSchedule` for
physical train phase; there is no independent cognitive train timetable.
It does **not** move meshes, navigate roads, change ownership, render, or invoke
an external service. The physical host supplies observations and consumes
intent. This is a procedural cognitive model, not a claim of human consciousness.

## Integration contract

### Connected district and embodied residents

Production `TownSimulation` uses a compact 20-intersection grid with 80 sidewalk
corners. The navigable bounds are 94 × 109 (10,246 square units), one full-width
twenty-unit block row shorter than the previous compact town. The original downtown streets and railway are
unchanged. `TownLayout.Sites` supplies the same positions and facing directions
to cognition, physical entrances and the renderer. Doors connect to their own
sidewalk block before curb bays are allocated; a coincident doorstep and
sidewalk approach share one node.

The six apartment identities remain. Outer courts use a short off-road courtyard
approach from the final sidewalk corner; their physical doors remain within the
diorama's border, while the street graph stops at Z=66. Site facing includes both
axes, so the civic buildings across the last street face the correct sidewalk.

Place and room IDs are stable across the layout change. On import, goals for
retained places use the new coordinates. Incidents beyond the compact district's
retained northern courtyard extent retain their original locations and historical information but
are marked resolved; any live response goals to them are cleared. The existing
bounded history retention policy still applies.

`ResidentAppearance` uses a separate derived random stream, so selecting a head,
body, leg or footwear style does not consume cognition randomness. The C# snapshot
supplies category, height, width and component indices; JavaScript composes and
animates those parts without choosing activities.

The reactive tree notices nearby open food stores when hunger exceeds .68.
Physical arrival, indoor entry and sampled purchase/eating duration must complete
before hunger changes and a shopping bag appears. Books, bread and groceries have
bounded carrying lifetimes that persist with version-2 histories; missing fields
in older histories default to empty hands. Mail and schoolbooks are role/context
appropriate authoritative intents, not random renderer props.

Residents have private home units. Bed duration varies with personality and
sampled dwell; the host reports actual room occupancy, sleep and lamp state.
Windows are instanced, with per-room color also applied to emissive radiance.
Empty and sleeping rooms remain dark; awake occupants light their own window.
The resident inspector exposes composition, carrying and current room state.

All engine types belong to `Americana.Simulation.Intelligence`.

```csharp
var brain = new IntelligenceWorld(seed: 1946, capacity: 300, vehicleCapacity: 80, expanded: true);
brain.Configure("randomness", 1);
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
| `void Configure(string key, double value)` | `randomness`, `sociability`, `eventFrequency`, finite values clamped to 0–3; unknown keys throw. |
| `void Step(double dt, double elapsed, double hour, string weather, int population, IReadOnlyList<AgentObservation> agents, IReadOnlyList<VehicleObservation> vehicles)` | `dt` 0–60 seconds, monotonic elapsed, finite hour. Host normally uses its fixed simulation timestep. |
| `AgentIntent GetIntent(int id)` | Current physical request, not an asserted physical outcome. |
| `InspectorReport Inspect(int residentId)` | Full identity/personality/needs/emotion/preferences/schedule/utility/BT/GOAP/relationships/memory/information/reasoning. |
| `InspectorReport InspectVehicle(int vehicleId)` | **Complete owner inspector**, plus ownership, observed transport stage, parking/breakdown and incidents; host appends actual route/occupants. |
| `string ExportMemory()` / `void ImportMemory(string json)` | Source-generated, versioned, seed/capacity-checked JSON; invalid input throws `InvalidDataException`, atomically. |

Additional public members:

```csharp
void SetFocus(double x, double z);
double GetPerceptionRange(int id);
IReadOnlyList<ScheduleEntry> GetSchedule(int id);
IReadOnlyList<ChoiceEstimate> EvaluateChoices(int residentId);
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

`RequestActivity` is an optional host/player errand, not a bypass: opening hours,
ownership, known incident, capacity, tools/supply availability and physical
navigation still apply. Nonurgent requests respect commitments; urgent ones
interrupt coherently. `NotifyInterrupted` releases reservations and both sides
of a conversation; use it for an unreachable route, host-directed cancellation,
or physical actor retirement. Merely setting observations inactive also releases
reservations and terminates reciprocal social commitments.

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
that completion edge to deposit a letter exactly once. A postal work shift is
`work/sorting` at Maplewood Post, not a mailbox deposit. The `delivering` gesture
is emitted only with a valid actual `MailboxIndex` in 0–5.
Planned actions contain `Name`, `AffordanceId`, `Preconditions`, `Effects`.
Destinations are actor stands/door approaches, not building centers.

Inspectors have the exact shapes:

```csharp
InspectorReport(string Id, string Name, string Occupation, string Behavior,
    string Reasoning, IReadOnlyList<InspectorSection> Sections);
InspectorSection(string Title, IReadOnlyList<InspectorRow> Rows);
InspectorRow(string Label, string Value, double? Fraction = null);
```

Other useful DTOs: `Needs(Hunger, Fatigue, Social, Stimulation, Safety,
WorkObligation = .2, Comfort = .2)`, `Emotion(Valence, Arousal, Stress)`,
`ScheduleEntry`, `Relationship`, `MemoryEntry`, `KnownInformation`,
`ChoiceEstimate`, `Reservation`, `TrainSchedule`.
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

Seven needs continuously evolve, including inactive residents. Hunger/fatigue
accumulate; social and novelty pressure depend on extraversion/curiosity.
Daytime work obligation grows with conscientiousness and falls after real work.
Safety and comfort respond independently to observed indoor shelter, rain and
local crowding. Completed activities produce bounded need reductions; emotion
relaxes toward current pressure and responds to successful work/social contact.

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
and duration variation come from each resident's seeded RNG. Commercial shifts
stay within the real building's opening hours.

The same `ScheduleEntry` work interval initializes private shift `Opens/Closes`,
scores scheduled work utility and governs continuously evolving work obligation.
Breakfast, social time and sleep are offset around that personal work interval.
`GetSchedule(int id)` returns the exact read-only routine used by the engine.
Schedules reconstruct deterministically from seed rather than copying one
uniform timetable into every identity.

Postal residents work at the actual Maplewood Post. Their private shift is
**work/sorting letters**; a separate delivery window encourages visits to real
mailboxes. Sorting never emits a delivery gesture or mailbox completion.

Utility uses need pressure, personality, individual preference, time-of-day
schedule, travel distance, weather and remembered familiarity. Work/delivery
explicitly score `WorkObligation`; shelter/rest score `Comfort`. Preferences
reinforce slightly after completed activities. Choice is stable softmax:
subtract the largest utility before exponentiation; temperature is
`0.12 + 0.75 * randomness`. Setting randomness to zero makes choice sharp but
does not eliminate seeded stochasticity or semi-Markov dwell variation.

Actual typed behavior nodes implement `Failure / Running / Success`,
`ReactiveSelector`, and `ReactiveSequence`. The cognitive hierarchy is:

1. reactive emergency assistance;
2. a mutually accepted social commitment;
3. a committed GOAP sequence, with guarded reconsideration;
4. local mutual invitation;
5. softmax selection and GOAP planning;
6. idle fallback when nothing is eligible.

An existing commitment is protected from incidental utility changes. After its
minimum interval, a replacement utility must exceed the current goal by 1.4 to
cause replanning. An eligible nearby emergency may preempt a commitment and
records why. A physical navigation timeout **fails** the goal after 240 seconds;
it never pretends arrival or applies successful activity effects.

Successful **stochastic** goal selections also create persisted `decision`
episodes, not just transient inspector rows. `MemoryEntry.Decision` contains a
typed `DecisionMemory(SelectedAffordanceId, Activity, Utility, Probability, Reason,
Candidates)`; each candidate is a `ChoiceEstimate` with utility, probability and
reason. History retains at most 16 decisions with at most 12 candidate estimates
each (the most probable candidates plus the selected choice). Failed eligibility
or reservation attempts do not manufacture successful decision memories.
The inspector exposes this historical evidence in **Remembered decisions**.

## GOAP and physical execution

Uniform-cost graph search uses bitset facts, prerequisite checks, add/remove
effects, a priority queue and best-cost visited states. It plans a normal visit
as `Navigate goal → Perform activity`. Assistance without tools plans:

1. `Navigate supply` at Harris Hardware;
2. `Acquire tools` (requires observed arrival and actual indoor entry);
3. `Navigate goal` (requires tools);
4. `Perform assist` (requires observed arrival and tools).

The unused supply branch is not appended to every plan: graph search selects the
cheapest fact-satisfying route. Opening a shop, finding tools, learning an incident
or losing a reservation changes real eligibility/execution.

The executor retains the GOAP action index while BT leaves run. Navigation
requires observed distance under 1.25 units **and** `Moving == false`.
An already-authoritative `Inside` observation at the same indoor target also
proves arrival, even when the last entry-animation frame still reports
`Moving == true`. Cognition preserves the interior intent rather than ordering
an exit/re-entry loop; it does not infer arrival from elapsed time.
An interior activity requests `Inside = true` on observed arrival and waits for
observed `Inside` before starting its dwell. Completion sets `Inside = false`.
Host entry/exit animation remains authoritative.

For a distant goal (>35 units), an owner may request its active, nonbroken car:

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

Dwell is a bounded lognormal sample using Box–Muller, activity duration and
patience (3–180 seconds). This is semi-Markov state duration, not a periodic
fixed-role timer. Time only completes **performance after observed arrival**.

## Places, discovery and reservations

Semantic proxies cover 18 building/home/landmark destinations and six selectable
mailboxes (24 actual selectable places), plus six park resting stands and
separate diner-patio/railway-platform activities. Source-grounded IDs and safe
stand coordinates:

| ID | Stand X,Z | Activity / capacity |
| --- | --- | --- |
| barber | -28.05,-13 | groom / 2 |
| pharmacy | -28.05,-3 | shelter / 4 |
| bakery | -28.05,7 | Rose's Bakery: eat / 4 |
| hardware | -6.933,-26.9 | Harris Hardware: shop and tool acquisition / 5 |
| books | 3.067,-26.9 | read / 3 |
| post | 13.067,-26.9 | Maplewood Post: post a letter / 4 |
| general | 13,37.1 | Whitman's General: shop / 5 |
| diner | -.5,37.5 | Zofia's Diner: eat / 8 (door is -.5,36.8) |
| cafe | -9,37.6 | Zofia's outdoor café tables: socialize / 6 |
| theater | -33,37.85 | cultural stimulation / 16 |
| gas | 33,33.4 | shop / 3 (door is 33,32.7) |
| station | -33,-27.95 | station entrance: explore / 8 |
| platform | -33,-47.5 | outdoor railway platform: explore / 12 |
| home-0, home-1, home-2 | 28.12,-10; 28.12,10; 33,-28.12 | shared shelter entrance / 8 each |
| fountain, clock | 5,4; -7,-9 | view/explore / 8,6 (meshes are 2,1.5 and -7,-6) |
| gazebo, newsstand | 12,-9; -12,26.8 | socialize, read / 8,3 |
| bench-0…5 | -6,5.75; 7,6.75; 7,-6.75; -8,10.75; 10.75,2; -10.75,2 | rest / 2 each |
| mailbox-0…5 | 25.7,-7.05; 25.7,12.95; 25.7,-30.05; -12,-26.15; 12,38.75; -25.5,12.95 | postal delivery / 1 each |

Names and building associations are grounded in the actual `world.js` shop calls,
door transforms and `world.register` order, not earlier assumed storefront labels.
`PlaceId` is the actual rendered `place-N` ID; private apartment beds point to
their real home building while `ResidentIdentity.Home.Id` remains a unique
semantic apartment unit. The outdoor café and railway platform are additional
activities at the actual diner/station, not fictitious buildings.
Render correspondence is exactly: `place-0` barber, 1 pharmacy, 2 bakery,
3 hardware, 4 books, 5 post, 6 general, 7 theater, 8 diner (also patio café),
9 gas, 10 Anderson home, 11 Bennett home, 12 Wilson home, 13 station (also
platform), 14 fountain, 15 clock, 16 gazebo, 17 newsstand, 18–23 mailboxes.
The six unregistered park benches retain semantic `bench-N` IDs. Their actual
mesh centers are (-6,5), (7,6), (7,-6), (-8,10), (10,2), (-10,2); standing
targets are .75 units in front, respecting each bench's rotation. The removed
`tailor` alias had no corresponding building.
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

Physical perception uses an eight-unit spatial hash. Conversations require
active, outdoor, unoccupied residents within three units; a participant cannot
accept another partner during a protected goal/conversation or pair cooldown.
**Both** independently sample acceptance using extraversion, agreeableness,
social pressure, stress, fatigue and prior trust. A rejection records an honest
decline and adds a short cooldown; an accepted invitation creates reciprocal
partner IDs and the same commitment deadline.

Accepted partners first perform a real C# **greeting** phase (1.8 seconds for
introductions, 1.2 when both recognize prior meetings). The intent exposes
`Activity == "greeting"` and `Gesture == "greeting"` before `conversation/talking`.
Prior relationships produce explicit recognition narratives and persisted
greeting episodes. Information exchange begins when the greeting progresses to
talking, not at the initial invitation.

Completion strengthens both relationships, relieves social pressure, improves
emotion, records episodes and applies a 25–60 second pair cooldown. Separation,
inactivity or emergency interruption clears both partners without manufacturing
a completed interaction. Completed gatherings of four or more nearby neighbors
can spawn a new gathering incident with a cascade cooldown.

Information is learned by witnessing an incident locally, or through an actual
accepted conversation. Sharing forwards up to three active incident beliefs with
source resident ID, learned time and confidence multiplied by .9. It is not
global broadcasts disguised as friendship. Rain/train are public sensory
announcements; other incidents use an 18-unit witness radius.

## Cascading events and host obligations

`TownEvent` exposes `Id`, `Kind`, `Title`, `X`, `Z`, `Started`, `Expires`,
nullable `TargetId`, `Resolved`, `KnownBy`, and explicit `Resolution`.
Kinds are `breakdown`, `congestion`, `gathering`, `rain`, `train`, `emergency`.

Normal seeded hazards generate rain, breakdowns, emergencies and gatherings
without requiring a preexisting `Broken` observation. Breakdown targets an
observed active vehicle; it can cascade into a smoky-engine emergency. The host
derives its physical broken/repair state from these incident results. Observed
`Broken` can also introduce a previously unknown incident.

`VehicleObservation.Yaw` uses the physical host's heading (forward
`sin(yaw), cos(yaw)`). The incident remains at the motor's actual location; its
response affordance follows the latest observed vehicle pose at a reachable
same-side **sidewalk stand outside the body**. Horizontal/vertical lane offsets
of 1.65 and parked offsets of 6.6 map to sidewalk offsets of 5.1 from the nearest
road center. Thus a car at z=49.6 beside road z=43 is attended from z=48.1, not
from inside the car. Intersection corners and footprint clearance are respected.
Normal breakdowns last 240 seconds and emergencies 180 seconds, allowing tools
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

Congestion derives from at least three vehicles stopped for eight seconds near
one another, excluding parked cars. Observed renewed traffic resolves it.
Rain events supply `WeatherOverride == "rain"` while active. Pass **configured**
weather to `Step`, not the previous frame's engine override, to avoid a feedback
loop; use the override for rendering and effective host conditions.

Train arrival emits only when the shared
`Americana.Simulation.TrainSchedule.Sample(elapsed).State` transitions into
`Phase.AtPlatform`, exactly as the physical host renders it. Clock crossing
15.25 **cannot** announce arrival. The current shared schedule reaches the
platform at elapsed 42 + 120*N and departs at 65 + 120*N; cognition does not
reimplement those phase formulas. `platform` is available only while that exact
sample is `AtPlatform`; general station waiting/exploration stays separately
available. Arrival incidents expire at the sampled departure. `Train` exposes
legacy nominal `NextHour`, current platform presence in `Arriving`, `Until`,
and `NextElapsed` obtained by bounded sampling of that same schedule.
Train arrivals can spawn station gatherings.
Physical train geometry/motion belongs to the host.

## Persistence, bounds and determinism

Version **2** JSON uses `IntelligenceJsonContext`, a source-generated
`System.Text.Json` context with unknown-property rejection. Engine serialization
does not need reflection, dynamic types, unsafe casts, dependencies or services.
It persists the seed/capacities/clock/configuration, resident/world RNG states,
seven needs, emotion, preferences, episodes, relationships, information,
discovery, cooldowns and recent events. Saved goal metadata is also available.

Import validates the entire payload in an isolated same-seed registry before
mutating the live world. Wrong version/seed/capacity, malformed JSON, duplicate or
invalid identities, nonfinite/out-of-range needs, invalid relationships,
unreciprocal social state and overbooked reservations fail explicitly.

**Navigation is not restored as a physical fact.** Import drops transient
reservations, partners, boarding, indoor state and performance timers. Saved
goals replan from the next active physical observation and currently held tools.
Host must set its elapsed clock to `brain.Elapsed`, clear its motion remainder,
and provide its reconciled fresh poses. Re-export may differ in transient fields;
durable memory roundtrips unchanged. Identical restored worlds and fresh
observations replay deterministically.

Bounds: 64 episodes (including at most 16 decisions, 12 candidates each) and 32 relationships/information beliefs per resident;
16 simultaneous incidents, 48 retained incidents. Episodes decay on a 600-second
scale; trust/affinity decay over 7200 seconds; stale relationships expire;
information expires after 1200 seconds or incident retirement. Resolved event
retirement removes stale semantic discovery/information but keeps bounded
historical episodes. These are elapsed-time model constants, not wall-clock time.

## Performance, diagnostics and native checks

The browser runs the physical host and cognition in one dedicated .NET worker.
The configurable total defaults to four independent runtimes: one state owner
and three helpers. At each fixed step, helpers partition immutable resident
observations and calculate the same capped neighborhood counts as the serial
spatial hash; the owner awaits those results before applying needs and commits
all state in order. Helpers also produce optional animation poses. Helper errors
or timeouts revert to owner-side crowding and local pose animation. If worker
startup fails, the host falls back to the main thread. A running owner crash
halts the simulation with a reload notice rather than pretending to reconstruct
in-flight movement; persisted cognition may be restored on reload.

This uses isolated .NET runtimes and messages, not shared-memory WASM threads.
WebGPU is an independent optional rendering workload: a compute shader updates
rain particles, whose results are read back for WebGL geometry. It does not run
C# cognition. CPU animation handles unavailable or lost devices. See the UI
status and `--workers` native regression for the active configuration and
parallel/serial parity.

Helper messages carry coordinate/flag triples rather than full resident records.
An eight-unit sparse cell map queries only cells intersecting the four-unit
crowding radius, retaining the exact inclusive radius and nine-neighbor cap
(including the subject when eligible). Finite coordinates must also fit the
supported cell-index range. Physical car/resident cell lists are cleared and
reused at both original rebuild boundaries; query and update order are unchanged.

When `MessageChannel` is available, each owner has direct links to the configured
helpers. The rendering thread does not relay each query or assemble its results.
Port generations cancel in-flight requests safely during reconfiguration; pool
epochs ignore delayed failure notices, and disposed seed owners detach their
helper-side ports. A failed helper request returns to exact owner-side crowding
and posts an explicit UI notice. Browsers without channels retain the message
relay. `helperMetrics()` reports actual helper export time separately from total
callback wait.

`maplewood.lifeMetrics()` reports cumulative advance calls, fixed-step helper
requests, non-helper owner wall time, helper callback wall time and snapshot
serialization. Helper time includes transport and scheduling; these are not
GPU timings. Two matched foreground Chrome measurements at 300/80 and four
workers, on the unchanged 12,126-unit map, reduced helper wait from 12.9–13.1 to
5.9–6.3 ms per step and advance wall time by 37–41%. Simulation remained near
1× before and after. Main-thread render cost did not reliably improve; animated
matrix preparation and WebGL submission remain substantial. Native identical-state
checks preserve snapshot and memory hashes and reduce crowding-job time from
1.256 to .027 ms. These measurements do not promise an FPS increase.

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

`Tests/IntelligenceChecks.cs` defines `public static class IntelligenceChecks`
with `public static void Run()` and no top-level entrypoint. The focused native
suite covers seeded replay/different seeds, unshifted trait streams, meaningful
personality softmax influence, seven bounded evolving needs, weather/crowding/
shelter/work satisfaction, true tool-acquisition GOAP, physical BT progression,
capacity/closure/release, observed car boarding/parking/exit, mutual invitations,
relationship memory/provenance/cooldowns, commitment interruption, atomic
versioned persistence and advancing actual restored worlds, normal-seed organic
events, camera LOD and 300 residents/80 owners.

An isolated `net11.0` console harness can link the engine files and the check
file plus `Simulation/TrainSchedule.cs` and call `IntelligenceChecks.Run()`. No project-file or existing test
entrypoint edits are required by this engine.

The integrated native physical regression is
`dotnet run --project Tests/TownChecks.csproj -c Release -- --incidents`.
Its seed-2046, 240-resident/60-vehicle, frequency-3, 1000-second fixture latches
real incident resolutions and requires matching `Completed assist` activity
memory with the **same event ID** and timestamp **before expiry**. It passes
without teleporting residents. The original blocker was an interior-entry
feedback loop: the host's first authoritative indoor observation still carried
the entry animation's `Moving` flag, so cognition incorrectly withdrew `Inside`
and repeatedly forced exit/re-entry. Accepting that spatially valid indoor proof
allows actual tool acquisition and subsequent physical roadside assistance.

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
The navigation lens uses the actual directed lanes and sidewalk graph.
The `--society` regression covers both seed 1946 and the alternate seed 2046 at
14:00 with events disabled, for 900 seconds at 300 residents/80 vehicles. It
requires unchanged-goal arrivals in the final 300 seconds, a three-minute
congestion budget, and no unfinished two-minute wait at the horizon.
The accepted seed-1946/2046 fixtures reported 56/60 completed same-goal arrivals,
including 22/19 late arrivals; their cleared historical maximum waits were
90.9/135.6 seconds. Those are observed busy queues, not perpetual stalls.
`--neighborhood` separately covers the exact compact area, reproducible composition,
food purchase/carry persistence, new-district crossings and actual school,
market and apartment entry/dwell/sleep/lights/exit.

Commercial
socialize performance can relieve social pressure without a reciprocal
conversation; only accepted outdoor conversations build relationships/diffuse
news. Tools are an abstract reusable prerequisite, not an economic inventory.
Emergency assistance is a procedural help model, not medical treatment.
Apartment units and work stations are semantic, not hundreds of rendered rooms.
There is no external-language-model dialogue or real-world cognition claim.
