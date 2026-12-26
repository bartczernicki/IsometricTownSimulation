# How Maplewood works

[Summer of '46](../README.md) · [Developer guide](DEVELOPMENT.md) · [Checks](TESTING.md)

[Simulation logic](#simulation-logic) · [Where to change a calculation](#where-to-change-a-calculation) · [Implementation](#implementation) · [Rendering](#rendering-and-lighting)

## Artificial society

The road network covers **15,762 square units** with 32 intersections and 128 sidewalk corners. The 92 motor vehicle spaces include the two pumps and the tow truck’s stand. Eight shared racks provide 16 separate bicycle spaces, including two at North Elm Court. The residential street at Z = 110 connects the northern courts and garden to the rest of town.

Residents are composed from independently seeded child/woman/man proportions, four head and body styles, three leg styles and four period footwear styles. The simulation tracks purchases, books, mail, schoolbooks and tools. Residents must reach a food stop and finish eating to satisfy their hunger. Every resident has an address. The three cottages have four rooms each. Six apartment buildings each have 48 rooms and two furnished balconies. The C# simulation controls arrivals, rest, sleep, waking, departures and the light in each room.

The default town has **240 residents and 60 owned vehicles**, with controls for up to **300 residents and 80 vehicles**. Residents have seeded identities, occupations, preferences, individualized daily routines, seven changing needs, emotions and relationship histories.

Breakdowns, smoke emergencies, congestion, gatherings, rain you choose and real station arrivals can interrupt plans and spread through witnesses and conversations. The locomotive's physical platform phase is the same C# schedule that enables arrival and boarding affordances. Postal sorting is work at the post office. Letter-deposit gestures occur only at real mailbox goals.

See [the cognition architecture and algorithms](INTELLIGENCE.md) for the data model, utility scoring, decision priorities, planning, social dynamics and persistence contract.

## Simulation logic

A town starts in [`App.StartTown`](../App.razor.cs). For a fresh town, `OnAfterRenderAsync` starts the [host](../IsometricTownSimulation/Workers/LifeHost.cs) once the canvas exists. For a [saved town](STARTUP-MENU.md#resuming-or-deleting-a-town), the host restores the selected history and settings before leaving the chooser. Both the worker and local host use [`TownSimulation.CreateGame`](../IsometricTownSimulation/TownSimulation.cs) to build the map. [`Society.Initialize`](../IsometricTownSimulation/Residents/Society.cs) connects entrances, assigns homes and links each vehicle to its owner before choosing parking.

### From one frame to the next

The interactive town runs in 0.05-second steps. The local host and a single worker call `TownSimulation.Advance`, which delegates to `Society.Advance`. With extra workers, [`LifeWorker.Advance`](../IsometricTownSimulation/Workers/LifeWorker.cs) calls `Society.AdvancePacked`. Both paths use the same step methods below.

```mermaid
flowchart TD
    prepare["PrepareSocietyAdvance<br/>Accumulate time"] --> due{"Step due?"}
    due -->|Yes| beginStep["BeginSocietyStep<br/>Clock and positions"]
    beginStep --> finish["FinishSocietyStep<br/>Decisions and motion"]
    finish --> due
    due -->|No| snapshot["SocietySnapshot<br/>Collect the frame"]
    snapshot --> render["WorkerSnapshots.Encode<br/>Send to the renderer"]
```

Each step starts with one set of positions for everyone. Extra workers can count nearby residents from those positions before [`Society.FinishSocietyStep`](../IsometricTownSimulation/Residents/Society.cs) runs the following operations in order.

1. `Fuel.Update` processes the pumps. `IntelligenceWorld.StepSamples` passes observations to `UpdateMinds`, which counts neighbors locally if needed, updates needs and runs decisions that are due.
2. `Recovery.UpdateWorkshop` and `Schedule.Update` run before deliveries, police, gatherings and incidents.
3. `MoveResident` calls `StepResident` for each active resident. After `Pepper.Step`, `RebuildSpatialIndex` gives drivers the updated pedestrian positions.
4. `Breakdowns.Update` runs before each local vehicle takes its turn through `MoveRecovery` or `MoveOwnedVehicle`. `Visitors.Step` moves visiting traffic last.

When no whole step remains, `SocietySnapshot` collects the frame. A paused frame can still reflect edits to the clock or population. [`WorkerSnapshots.Encode`](../IsometricTownSimulation/Workers/WorkerSnapshots.cs) encodes a full first frame followed by incremental updates.

### How a resident chooses

For a choice within a schedule, the controller checks availability and calls
[`RoutineChoices`](../IsometricTownSimulation/Intelligence/RoutineChoices.cs).
For example, a pupil needs an available desk before drawing a departure time
or missing class. These choices use the same utility, temperature and probability
calculation as a free activity. [Decision coverage](INTELLIGENCE.md#decisions-within-a-routine)
counts them separately from assignments, social interactions and waits.

[`IntelligenceWorld.UpdateMinds`](../IsometricTownSimulation/Intelligence/IntelligenceWorld.cs) updates needs even for inactive residents. Residents on duty or under a service controller can still hear news. For residents free to choose, `Decide` checks these priorities in order and stops as soon as one applies.

| Order | Check in `Decide` | Result |
| --- | --- | --- |
| 1 | `TryEmergency` | Respond to an eligible emergency. |
| 2 | `mind.Partner` | Keep an accepted conversation. |
| 3 | `TryNearbyRelief` | Look for nearby food or urgent rest. |
| 4 | `ProtectGoal` | Keep the current plan if it still merits protection. |
| 5 | `TrySocial` | Try to start a conversation. |
| 6 | `TryChoose` | Score eligible activities, draw one and plan the trip. |
| 7 | `Idle` | Wait until the next decision. |

`ProtectGoal` uses `ScoreActivities` to compare utilities while the resident still holds a reservation. If the goal changes, `TryChoose` calls `Evaluate` to score the options again and assign probabilities. Releasing the reservation matters because the old destination must now pass the same travel and response checks as the others.

### Where to change a calculation

| Rule | Method or data to reuse | What stays with the caller |
| --- | --- | --- |
| Setup limits | [`TownSetupOptions.MaxSeed`, `MaxPeople` and `MaxTraffic`](../IsometricTownSimulation/Intelligence/TownSetupOptions.cs) | Setup and in-game controls display the limits. `Validate` checks the settings. |
| Original map headcount | [`TownSimulation.ActivePopulation`](../IsometricTownSimulation/TownSimulation.cs) | The original map checks again after each clock slice. The interactive town uses household schedules at night. |
| Entrance placement | [`TownSimulation.FindSidewalkCorners`](../IsometricTownSimulation/TownSimulation.cs) | Stores and apartments share a block lookup. [Apartment entrances](../IsometricTownSimulation/Housing/Neighborhood.cs) adjust for shallow parking bays. |
| Pedestrian clearance | [`SceneGeometry.WalkingPositionClear` and `WalkingPathClear`](../IsometricTownSimulation/Geometry/SceneGeometry.cs) | Check standing spots and whole steps with one body radius. [`Society.VehicleBlocksStep`](../IsometricTownSimulation/Residents/Society.cs) checks moving vehicles. [`WalkDetours`](../IsometricTownSimulation/Transportation/Roads/WalkDetours.cs) reuses both kinds of clearance around obstacles. |
| Decision timing | [`IntelligenceWorld.UpdateMinds`](../IsometricTownSimulation/Intelligence/IntelligenceWorld.cs) | Camera distance sets a minimum interval. Duties and physical assignments determine who can respond. |
| Activity scores and chances | [`ActivityEvaluation.Estimate`](../IsometricTownSimulation/Intelligence/DecisionMaking/ActivityEvaluation.cs) and [`ActivitySelection.AssignProbabilities`](../IsometricTownSimulation/Intelligence/DecisionMaking/ActivitySelection.cs) | `ScoreActivities` filters destinations. `TryChoose` calls `ActivitySelection.Sample` once for the draw. The inspector reads recorded choices. |
| Memory strength | [`MemoryRetention.Decay`](../IsometricTownSimulation/Intelligence/Memory/MemoryRetention.cs) | `Snapshot` captures the current strength of each episode for the inspector and saved towns. |
| Directions and distances | [`Point.FromYaw`, `Dot` and `Cross`](../IsometricTownSimulation/Geometry/Point.cs) | Movement and collision checks choose their own clearance margins. |
| Junction clearance | [`Maneuvers.JunctionEnd`](../IsometricTownSimulation/Transportation/Roads/Maneuvers.cs) | `InGrantedJunction` tests the vehicle's position. `ReleaseClearedJunctions` also accounts for trailers and reserved maneuvers. |
| Blocked lanes | [`VehicleRecovery.BlocksLane`](../IsometricTownSimulation/Transportation/Recovery/VehicleRecovery.cs) | Police, departing drivers and recovery routes use the same rule. `Recovery.BlocksTraffic` ends when towing begins. |
| Crossing on foot | [`TownSimulation.FollowWalkingPath`](../IsometricTownSimulation/TownSimulation.cs) | Start the curb wait, check the signal, then check junction priority in `TrafficBlocksCrossing` and the walking segment in `CrosswalkOccupied`. |
| Vehicle clearance | [`BodyHull.WithinReach` and `ProjectedRadius`](../IsometricTownSimulation/Geometry/BodyHull.cs) | `Society` checks parked positions. `Maneuvers` checks the full route interval before comparing individual segments. |
| Parking layout | [`ParkingManager.BayAccessPath`](../IsometricTownSimulation/Transportation/Parking/ParkingManager.cs) | During setup, `BayClear` and `BayConflict` share the entry and exit curves for each space. |
| Parking space overlap | [`ParkingManager.BlockedByAnotherVehicle`](../IsometricTownSimulation/Transportation/Parking/ParkingManager.cs) | Trip planners check reservations, bay type and walking distance separately. Initial placement checks only vehicles already placed. |
| Resident and vehicle reports | [`Society.Inspect`](../IsometricTownSimulation/Residents/Society.cs) | `InspectResident` reads one [room](../IsometricTownSimulation/Housing/Neighborhood.cs). `InspectVehicle` adds road details only for a full report. |
| Event bubble text and icon | [`bubbles` in event-bubbles.js](../wwwroot/js/event-bubbles.js) | `draw` picks the entry for the visible event or uses the default pair. |

When changing a shared rule, run the relevant [checks](TESTING.md) and compare `--replay` output before and after. For a cleanup that preserves behavior, all eight snapshot and memory hashes should match.

## Implementation

Start with [`TownSimulation.cs`](../IsometricTownSimulation/TownSimulation.cs), the only C# file at the root of the simulation folder. It provides the public API, creates the feature classes and coordinates the simulation clock. Each stateful feature receives its owning town and manages its own state. The native checks extend `TownSimulation` through its `partial` declaration in the test project.

Every C# namespace under `IsometricTownSimulation/` matches its folder. To find `IsometricTownSimulation.Diagnostics.Lens`, open [`Diagnostics/Lens.cs`](../IsometricTownSimulation/Diagnostics/Lens.cs). It builds the developer overlays. [`Workers/WorkerDebugCache.cs`](../IsometricTownSimulation/Workers/WorkerDebugCache.cs) decides when a worker can reuse one. Nested types include their enclosing type in the filename, as in [`TownStaff.Shift.cs`](../IsometricTownSimulation/Employment/TownStaff.Shift.cs).

| Feature folders | What to look for |
| --- | --- |
| [Residents](../IsometricTownSimulation/Residents/) | `Society` connects resident decisions to movement. `Courtesy` handles stepping aside for drivers and `Stories` supplies personal accounts. `Resident` and `ResidentPose` hold state and snapshot data. |
| [Animals](../IsometricTownSimulation/Animals/) | `Pepper` controls the dog's walks and scent stops. [`DogCompanion`](../IsometricTownSimulation/Animals/DogCompanion.cs) holds the dog's state. `DogPose` and `StrayPose` describe the animals in snapshots. |
| [Intelligence](../IsometricTownSimulation/Intelligence/README.MD) | Coordinates perception, motivation, [activity decisions](../IsometricTownSimulation/Intelligence/DecisionMaking/), planning, social interactions and memory. |
| [Activities](../IsometricTownSimulation/Activities/) | `ActivityLocations` connects paths to activity sites, `DailySchedule` assigns appointments and `NightWalks` guides guests home. |
| [Venues](../IsometricTownSimulation/Venues/) | `VenueVisits` handles bookings and seating. `Interiors` handles movement inside shops. |
| [Events](../IsometricTownSimulation/Events/) | `EventCoordinator` connects incidents to the town. `Moments` lets the viewer find and visit live scenes. |
| [Events/Random](../IsometricTownSimulation/Events/Random/) | `Arrest`, `Breakdowns`, `Fight`, `Fire`, `Gatherings` and `Incidents` |
| [Events/Scheduled](../IsometricTownSimulation/Events/Scheduled/) | `ScheduledEvents`, the [Saturday program](../IsometricTownSimulation/Events/Scheduled/SaturdayProgram.cs), train stops, mail runs, shop hours and the hourly fountain display. `Meals` handles lunch and dinner, and `Deliveries` handles all three supply trucks. |
| [Employment](../IsometricTownSimulation/Employment/), [Housing](../IsometricTownSimulation/Housing/) | `Workdays` handles shifts, `Homes` manages sleep routines and `Neighborhood` connects home entrances and reports room occupancy. |
| [Services](../IsometricTownSimulation/Services/) | [Delivery](../IsometricTownSimulation/Services/Delivery/) and [fire](../IsometricTownSimulation/Services/Fire/) poses, [`FuelService`](../IsometricTownSimulation/Services/Fuel/FuelService.cs) and [`PoliceDispatch`](../IsometricTownSimulation/Services/Police/PoliceDispatch.cs) |
| [Layouts](../IsometricTownSimulation/Layouts/) | [`TownLayout`](../IsometricTownSimulation/Layouts/TownLayout.cs) definitions for buildings, streets, crossings, parking, bike racks, loading stops, gardens and venue seating |
| [Geometry](../IsometricTownSimulation/Geometry/), [Rendering](../IsometricTownSimulation/Rendering/), [Diagnostics](../IsometricTownSimulation/Diagnostics/) | `SceneGeometry` clearance checks, collision shapes, ground marks and debug overlays |
| [Snapshots](../IsometricTownSimulation/Snapshots/), [Workers](../IsometricTownSimulation/Workers/) | Snapshot data, JSON serialization and worker updates |

### Transportation

[`IsometricTownSimulation.Transportation`](../IsometricTownSimulation/Transportation/) groups the town's road traffic, commuting, rail and towing code. For example, [`TownBicycles.TownLayout.cs`](../IsometricTownSimulation/Layouts/TownBicycles.TownLayout.cs) defines bike rack locations and [`Bicycles.cs`](../IsometricTownSimulation/Transportation/Vehicles/Bicycles.cs) handles how residents use them.

| Transportation namespace | Types |
| --- | --- |
| [`Transportation.Vehicles`](../IsometricTownSimulation/Transportation/Vehicles/) | `Bicycles`, `Visitors`, `Car`, `CarPose`, `EnginePose`, `VisitorPose` |
| [`Transportation.Roads`](../IsometricTownSimulation/Transportation/Roads/) | `Traffic`, `Maneuvers`, `WalkDetours`, `Lane`, `Node`, `Stop`, `Route` and its nested helpers |
| [`Transportation.Parking`](../IsometricTownSimulation/Transportation/Parking/) | `ParkingManager`, `ParkingBay` |
| [`Transportation.Commuting`](../IsometricTownSimulation/Transportation/Commuting/) | `Commutes`, `Commute`, `CommutePhase` |
| [`Transportation.Rail`](../IsometricTownSimulation/Transportation/Rail/) | `TrainPose`, `TrainSchedule` and its nested `Phase` and `Pose` types |
| [`Transportation.Recovery`](../IsometricTownSimulation/Transportation/Recovery/) | `VehicleRecovery`, `Recovery`, `RecoveryPose`, `RecoveryStage` |

### Workers and snapshots

The app runs locally in Blazor WebAssembly. C# owns decisions, physical movement and collisions at 20 simulated steps per second. A separate timer requests updates about ten times per second with one request in flight. Three.js interpolates the returned poses between updates. Camera actions go directly to the renderer, and slider changes are batched.

The first snapshot includes the layout, resident appearances, vehicle ownership, apartment addresses and posted hours. Subsequent ordered updates carry full-precision motion, activity poses, signal phases, fuel service, changes to live moments, changed venue and room state, and refreshed developer overlays. The browser caches gesture targets and interpolates motion between snapshots. Extra workers share crowd counts. The owner counts locally when alone or when helpers fail. Startup failure allows main-thread simulation. A failed active owner prompts a reload.

Drivers reserve intersections and parking corridors until the vehicle clears them. Pedestrians can finish a crossing, detour around parked cars or step back inside a blocked doorway. If a density change leaves a car or resident without room to reappear, the simulation finds a safe location or waits. The navigation lens shows the underlying lanes and sidewalks. See the [physical host notes](INTELLIGENCE.md#physical-host-rendering-boundary-and-model-limits) for the collision and journey checks.

## Rendering and lighting

The WebGL scene uses instanced geometry, articulated residents, opening doors, lighting, weather, animated storefronts and moving trains. Unchanged transforms and hidden model parts skip unnecessary work. A paused, stationary view redraws on demand. During the first shower the app compares CPU and WebGPU rain animation. WebGPU needs a usable device and a secure context such as localhost or HTTPS. The CPU handles unavailable or lost devices.

In the browser console, use `maplewood.diagnostics()` for FPS and elapsed simulation time, `maplewood.renderQuality()` for active graphics settings, `await maplewood.lifeMetrics()` for worker timings and update sizes, and `console.table(await maplewood.incidents())` for the bulletin data.

[`updateLighting`](../wwwroot/js/town.js) calculates the night level once for the town. [`updateLandmarkLighting`](../wwwroot/js/world.js) applies it to the landmark materials. After [`life.animate`](../wwwroot/js/life.js) positions the vehicles, [`vehicle-reflections.js`](../wwwroot/js/vehicle-reflections.js) projects their lit lamps onto the road and rail boundaries recorded when the town was built. The reflections share a single draw call.

On supported GPUs the renderer prepares night lighting shaders in the background. Lettering uses high-resolution canvas textures, with multisampling where the device and quality budget allow. Place names and story text use browser text. The **Aa** labels are useful at distances where individual storefront signs occupy only a few pixels.
