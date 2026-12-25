# Summer of '46

A living, procedural miniature of Maplewood, USA, on August 17, 1946.

Choose **Start with defaults** for a new morning or **Continue Maplewood** to reopen the original town for seed 1946. In **Set up town**, use **Town Year (Seed)** or **Random** to explore different residents, adjust their starting distributions and preview their choices. The story stays in 1946. [How setup, decision previews and saved towns work](docs/STARTUP-MENU.md).

[Run the town](#run) · [Explore Maplewood](#explore) · [Follow the simulation logic](#simulation-logic) · [Run checks](#checks)

## Run

Requires the **.NET 11 SDK**. No Node, npm, JavaScript build step, external assets, or paid dependencies.

```sh
dotnet run --urls http://localhost:5186
```

Open **http://localhost:5186**. The first run restores Microsoft's Blazor WebAssembly packages. All runtime graphics modules, fonts (system fonts), signs, and textures are local; nothing is loaded from a CDN.

Plain `dotnet run` and `dotnet build` use Debug. Use these for quick edits. Release builds, runs and publishes compile the town's C# code ahead of time (AOT) into WebAssembly. The first Release build can take several minutes.

Install the WebAssembly tools once for the .NET 11 SDK selected by `global.json`. A system-wide SDK may require an administrator shell.

```sh
dotnet workload install wasm-tools --skip-manifest-update

dotnet build
dotnet run --project Tests/TownChecks.csproj
dotnet publish -c Release
```

For a local AOT development build, run `dotnet build -c Release`, then `dotnet run -c Release --no-build --urls http://localhost:5186`. Publishing directly skips this separate build.

On Windows, a second local AOT build using the same intermediate directory waits for the first one to finish. This prevents ILStrip from reading a method list while another compiler is writing it. If you see the waiting message, let the first build finish or cancel the waiting command. You can run a separate build in parallel with `dotnet build -c Release --artifacts-path bin/another-build`.

Release publishing trims unused managed code. Both Release paths strip the IL bodies of eligible AOT-compiled methods while retaining metadata and code needed by the interpreter. To compare with the interpreter, add `-p:RunAOTCompilation=false` to a Release build or publish. Use the published site for deployment measurements.

The published `wwwroot` is a static Blazor WASM application. Serve it over HTTP with a fallback to `index.html` and the proper WebAssembly MIME type.

### GitHub Pages

In the repository, open **Settings → Pages**, then set **Build and deployment → Source** to **GitHub Actions**. After these files are on `main`, run **Actions → Deploy town to GitHub Pages → Run workflow**, or push to `main`. The deployment job links to the live site (by default, `https://bartczernicki.github.io/IsometricTownSimulation/`).

The workflow installs the SDK in `global.json` and its `wasm-tools` workload, publishes Release with AOT and IL stripping, then uploads only the published `wwwroot`. It uses the Pages base path and copies an uncompressed worker runtime alias from that publish's static asset manifest. Local `dotnet run` still serves `/`. Town saves stay in the browser origin where they were created and do not transfer from localhost to Pages.

## Explore

- Select **More Places → The whole block** to see the North End. Choose **Ott’s Bar** for a closer look, then set the clock to **12 AM**. On a phone, tap the clock at the top to open controls. **Town Events → Set the clock for…** also jumps directly to the start of any scheduled activity.
- Use **Aa** to toggle place names. The labels avoid open panels and live bubbles. Select a label to read its story and move the camera there.
- Drag to orbit, scroll or pinch to zoom, and right-drag or use two fingers to pan. Use the camera dock to visit the square, Main Street, station or school district. The house button restores the overview. Camera jumps respect reduced motion.
- Select a building, vehicle or neighbor for a story. **Follow along** tracks a moving resident or vehicle. The story shows the current activity, destination and recent memories when available. Expand **Agent intelligence inspector** for detailed reasoning, needs, relationships and plans. Vehicle reports include their owner and route.
- Select a car or bicycle and choose a name under **On board** to see the driver’s, rider’s or passenger’s decisions. Select **Follow along** on their card to stay with them when they continue on foot.
- **Space** pauses or resumes the town. **+** and **−** zoom. **Escape** closes the open help, bulletin, story or controls. Shortcuts leave input fields alone. You can still explore and change settings while paused.
- On small screens, open Town Controls from the top-right menu. Controls, stories and events take turns using the available space. Hover over a circled **i** for help, or pin it with a tap, click, Enter or Space. Use **Got it** or tap elsewhere to dismiss it.
- Select **Cinematic orbit** next to Pause in the bottom dock to circle the town slowly. Zooming keeps the orbit going. Drag the view or select a building, person, or vehicle to stop it.
- Drag the time slider or choose **Town Events → Set the clock for…** to jump to a new hour without changing **Let the day unfold**. If it’s on, the clock keeps running from the new time. If it’s off, the hour stays fixed. Clock presets still hold the chosen hour.
- The town starts with **Windy** selected. Watch gusts lift small leaves and roll twigs along the dry streets all the way to the tunnel blocks. Switch to **Clear**, **Cloudy** or **Rain** at any time. Rain brings umbrellas, puddles and a bulletin entry. Choosing a dry sky clears the rain immediately, even while paused.
- Change the pace and population. Under **The artificial society**, adjust the seed, randomness, sociability and event frequency. Randomness starts at 0.5 in fresh towns. **Developer lens** shows navigation, traffic, social links, perception, occupancy, intentions or the spread of news.

### Around town

- Rest the pointer on a building for just under a fifth of a second. The roof lifts and a card shows who is inside. On a touch screen, tap the building and choose **Take a closer look**. This keeps the room open on any device, even while paused. Use **Back to town** or **Escape** to return. Visiting a live indoor event also opens the room for that visit. A closed shop stays closed when you inspect it.
- Look through the windows at Ott’s Bar, Daily News, Bijou and diner to see people at work or at play. The roof stays on during ordinary business hours. Only businesses display **OPEN** and **CLOSED** boards. The school, playground, library, post office and railway station still list their hours on their cards.
- Try **Kamila Elementary School** before 4 PM. Give the pupils time to arrive, then watch them head down the aisles to their desks. Check **Inside now** to see what each visitor is doing. You can also look into the bakery, cinema, diner, station and all three cottages.
- Follow the streets past the press and Ott’s Bar to the new garden. Find four seats on the garden path and six apartment courts. Follow the through road west to the fire station, newsstand and dance studio, or east to the tree-lined paths. Both tunnels are a block farther out. Hover over the fire station or dance studio to lift the roof, or select either building from **More Places** to keep the interior in view.
- At **8 PM** on a dry evening, visit **Maple Court** or **Elm Court**. Neighbors take turns on the balconies. Open **Residents** to see apartment numbers, bedrooms, lamps and current activity. Select a name or tap a window at close range to open a 3D dollhouse. Drag to orbit and pinch or scroll to zoom. A resident's own card also offers **Find window** and **Look inside**. All 300 addresses stay the same.
- From **10 PM** look for animals near the wash tubs at Elm Court. All four gather between midnight and 4 AM. Watch for a cat swatting at a dog or a chase out of the wash yard. In the rain they shelter under the laundry roof. A night clerk still works the Chicago mail train when it stops at the station.
- At **Ott’s Bar**, open 5 PM to 2 AM, use **Inside now** to meet the pianist, dancers, bartender and diners. Let the clock run from 1 AM for last call, or choose **Town Events → Set the clock for… → 2 AM · Ott’s Bar lets out** to stage the closing crowd without playing the evening. **Visit** pauses at the entrance. Resume to watch the crowd leave. With **Let the day unfold** on, the clock continues past 2 AM.
- Each closing, 50–90% of the guests still inside leave unsteadily. Half of those guests get sick once, walk farther along the sidewalk, and pass out for two to five elapsed town hours. After waking, they walk home and sleep with the lights out until noon. The rest of the unsteady guests walk straight home. Curb splashes fade over the last half hour of their four town hours on the pavement. Choose **Town Events + Everyday Life** to spot an **Unsteady** bubble nearby.
- The **Daily News** runs from 4 AM until 2 PM. Watch the rollers carry the first edition off the press while the staff type and bundle papers.
- Follow Pepper and the dog walker on the morning trip to the square. Pepper trots ahead, falls behind and occasionally sniffs and marks a tree or hydrant while the owner waits.
- At 10 AM, watch the children leave Kamila Elementary in small groups. They adjust their strides to the classmates ahead of them and walk back after an hour of play.
- Drivers keep moving through clear green lights and unmarked intersections. At corners without lights, opposing traffic can pass at the same time and drivers pull away as soon as pedestrians clear their lane. Drivers stop on red and start accelerating on green as soon as their path is clear.
- Try 3:30 PM with clear skies. Give the neighbors time to walk over. At Iza’s Playground, children take turns on the swing and slide, build sandcastles and pair up for hopscotch or catch on the adjoining lawn. Look for a folded Daily News leaving the newsstand and an open paper on a park bench. Residents also read books, wait at the station and stop for a bite at Zofia’s three outdoor tables.
- Switch to **Rain** and zoom in on Main Street to see water spill off the roofs, ripples along the curbs and spray behind moving cars. Switch to **Windy** to see the flag ripple, laundry flutter and smoke drift downwind.
- Select a venue for its hours, current status and headcount, including staff. Door signs, window lights and admissions follow the town clock. School runs from 8 AM to 4 PM, the playground from 8 AM to 8 PM, and the diner from 6 AM to 11 PM. Rain closes the playground and the 7 AM to 10 PM patio. The railway station stays open overnight.
- Watch the four signals near the square and the shops. The white WALK and orange DONT WALK panels follow the traffic phases. Anyone still in the crosswalk when the light changes runs 35% faster to clear it. Sidewalks wrap around road ends. The outer streets near the station and gardens have fewer crossings, and all the school crossings remain marked.
- Miller’s serves fuel from 6 AM to 10 PM. An occupied vehicle pulls up to one of two pumps, the mechanic works the hose, the meter advances and the driver continues the original trip. The town does not track fuel levels. The separate workshop takes tow calls around the clock.
- Look for the steel bicycle racks by the station, bookshop, Main Street shops, diner, school and playground block, Maple Court, Elm Court and North Elm Court. Each rack holds two bicycles. Owners walk back to the rack where they left their bicycle, ride to a free space near their destination and finish on foot. If the closest rack is full, they try another nearby rack or walk the whole way.
- If a blocked turn cuts off a reserved rack, a cyclist can switch to another reachable rack nearby. A driver or cyclist held up by traffic can briefly shake a fist after missing a full green light or waiting eight simulation seconds on an unsignaled street. Reduced motion disables the gesture.

### Developer Lens

Choose a view under **The artificial society**. Lines and symbols sit on the ground, so zoom or rotate to see behind buildings. Hover over a mark or tap an exposed path to inspect it. Select a resident or vehicle to emphasize its information. The key folds up, and **×** turns the lens off. You can inspect a paused town.

| Lens | What to look for |
| --- | --- |
| Navigation | Footpaths, dashed crossings, entrances and directional lanes |
| Traffic | Upcoming turns, waiting vehicles, stop lines, free and reserved bays |
| Social | Relationships formed through encounters |
| Perception | Each resident’s sensing radius |
| Occupancy | Closed, empty and occupied venues, homes and individual seats |
| Intentions | Current paths and destinations, with a dashed final leg to the goal |
| Events | Incident locations and who passed the news along |

In **Traffic** and **Occupancy**, paired wheels mark bicycle spaces. A purple space is reserved for an arriving rider. A gold space is occupied. Hover or tap the mark to see the rack and the rider’s name.

### Town Events

The number beside **Town Events** counts live incidents and scheduled scenes. **Happening now** shows the newest first. **Today** lists sixteen activities for Saturday, August 17, 1946. Choose **Visit** on a live row, or scroll down to see how earlier incidents ended.

| Town time | What to watch for |
| --- | --- |
| Midnight–4 AM | Two cats and two dogs share the Elm Court wash yard. |
| 2 AM | Ott’s Bar lets out. Visit the sidewalk as the guests file out. The owner stays to clean up until 3:30 AM. |
| 4:30–6:30 AM | The first edition rolls off the press at the Maplewood Daily News. |
| 5–6 AM | A truck brings fresh produce to Parker’s Fresh Market. The driver carries one to four crates to the owner, one at a time. |
| 5–6 AM | A second truck brings breakfast supplies to Zofia’s Diner. |
| 7–8:30 AM | Pupils walk to Kamila Elementary, alone or with an adult. Summer classes start at 8 AM. |
| 9:30–11 AM | Gardeners tend the cabbages and harvest tomatoes for Zofia’s, weather permitting. |
| 10 AM | Pupils walk from Kamila Elementary to Iza’s Playground, play for a full town hour after arrival and return to their classroom. Rain keeps the class indoors. |
| Noon–1 PM | The lunch rush at Zofia’s. Guests take turns at the patio tables and a server carries a tray. Rain moves service indoors. |
| 2–3 PM | Couples practice swing dancing at the Maplewood Dance Studio. |
| 4–4:30 PM | Children leave school in small groups, wave goodbye, then walk home or over to Iza’s Playground. |
| 4–5 PM | Four musicians leave their homes early to play trumpet, trombone, clarinet and drums at the bandstand. The concert is visual only. Rain cancels the performance. |
| 4–5 PM | The driver from County Spirits unloads one to four cases of liquor at Ott’s Bar before the doors open. |
| 6–7 PM | The dinner rush brings a fresh crowd to Zofia’s Diner. Like lunch, dinner moves inside in the rain. |
| 7–8 PM | The usher tears tickets as the line moves into the Bijou Theatre. |
| 9 PM–2 AM | Piano and dancing at Ott’s Bar. The club keeps all 12 places available until the 2 AM closing. |

The road past Parker’s continues through two hillside tunnels. One or two visiting cars enter every one to two town hours, or every three to four hours from 10 PM to 6 AM. Look for the morning and afternoon supply trucks on this road too. Their arrival times depend on traffic. On the first morning the produce truck enters the tunnel approach at 6 AM, followed by the diner truck. On later mornings they deliver during the owners’ usual 5 AM preparation hour. The **On the road** slider sets the local fleet size. Zero clears ordinary traffic, including visitors. The fire department can still respond.

Two officers work from 7 AM to 7 PM and a third covers the night shift. They share one police wagon. A fight takes priority over routine patrols. The daytime beat officer can intervene on foot while the wagon responds. The first officer to reach the scene breaks up the fight and detains both participants. If the fight lasts 30 town minutes, one fighter falls and stays down for another 30 minutes. The officer waits for recovery before transport. Follow the arrest in **Town Events**. Both fighters spend four town hours at the station after booking.

From 2 to 2:30 AM, the night officer can also pick up nearby walkers who actually finished three drinks at Ott’s Bar. Guests who get sick and pass out are excluded. The 2 AM bulletin shortcut stages the crowd but does not serve drinks or generate a patrol arrest. Both kinds of jail stay start at booking; a patrol stay lasts two town hours, and residents walk out on release.

Follow a commuter from their doorstep to the car or bicycle they use for work and back home. Jumping to another hour reconstructs trips that would already be over. Vehicles and pedestrians in a crossing finish their live journeys. Some participants still need time to walk to the scene. If paused, resume to let them arrive. Each group gets one announcement per time window. Holding the clock at noon keeps lunch service going with different diners. At 4 PM the band keeps playing after dismissal ends. With Everyday Life enabled, watch individual shopkeepers turn the hanging signs at the posted opening and closing hours.

Under **Live Bubbles**, choose **Off**, **Town Events** (the default) or **Town Events + Everyday Life**. The browser remembers your choice. Arrows point to events outside the view. Everyday bubbles only appear for nearby activities in view. A **+** count opens a list of nearby moments. Each bubble gets 15 seconds of visible, unpaused time at any simulation speed. Time in a hidden tab or with bubbles off is free. Expiring a bubble leaves its active event available in the bulletin.

Tap a bubble or choose **Visit** on a live bulletin entry to zoom in and pause. A town-wide shower takes you to Main Street. Explore the frozen town, then choose **Resume**, use the dock or press **Space**. Closing the card leaves the town paused. If an event has already ended, the bulletin shows its outcome and the camera stays put.

Breakdowns, emergencies and gatherings can start at random. At **1× event frequency**, the average interval between eligible random triggers is 30 town minutes, or 30 seconds at normal speed. At **0×**, deliveries, passing traffic and trains still run, backed-up traffic can trigger congestion, and choosing rain still creates a weather event. A gathering appears when three or four neighbors have met. They spend a town hour taking turns telling stories and sharing news.

Fallen cargo accounts for 14% of eligible daytime event draws. Neighbors carrying tools get four town minutes to volunteer first. After that, a neighbor can offer to pick up tools if the trip fits before closing and leaves time to finish the job. An equipped neighbor can join while the first volunteer still needs tools.

At **1×**, apartment fires and pedestrian accidents each average about one per town day. Higher frequencies shorten the intervals. At **0×**, neither event starts randomly. A collision needs a car and an adult in its path at a crossing. The driver stops, and the pedestrian recovers after about 30 town minutes.

Select any apartment building and choose **Start Fire**, or pick one of the six courts in **Town Events** and press **Start Fire**. The camera moves to the building and the clock keeps its current setting. If paused, press **Resume** to watch the response. This works at **0×** event frequency and even when nobody is home.

Random fires start only in occupied buildings. Watch residents leave by the stairs or fire escape and gather outside. Four firefighters arrive in two trucks. The ladder crew brings callers down from balconies while the engine crew sprays water for two town hours. The next call can start once both trucks return to the station.

**Traffic** marks at least three drivers backed up on the same lane. They must be stopped for eight seconds on an unsignaled approach or through a full green at a signal. The event clears when the backup breaks up. Parked cars and normal red-light waits do not count.

When a car breaks down on the road, the driver checks under the smoking hood and continues on foot. Miller’s sends a tow truck to collect the car. Follow the incident in **Town Events** to see the tow, the assigned bay and the time left. Each call reserves one of two drive-through bays. New breakdowns wait until a bay is free. At low density, keep at least 84 residents and 4 vehicles active to include the tow truck and its driver.

Repairs take five town hours from delivery, five real minutes at **1×**. The timer runs overnight and with the clock held. Pausing freezes it and moving the daylight slider leaves it unchanged. The owner walks back to Miller’s and drives the same car out.

### Display and performance

**Render detail** starts on **Auto**, which adjusts resolution, shadows, ambient occlusion and bloom to match frame times. Choose **Full** to keep the highest supported detail or **Efficient** for 75% resolution, smaller shadows and no ambient occlusion. The browser remembers your choice when local storage is available. These settings leave the simulation unchanged.

**Life workers** starts with one worker. The town compares one, two and four workers during normal play, keeps extra workers only for a clear improvement and caches the result for up to seven days. You can select 1–8 workers manually after testing. The count includes the simulation owner.

## Artificial society

The road network covers **15,762 square units** with 32 intersections and 128 sidewalk corners. The 92 motor vehicle spaces include the two pumps and the tow truck’s stand. Eight shared racks provide 16 separate bicycle spaces, including two at North Elm Court. The residential street at Z = 110 connects the northern courts and garden to the rest of town.

Residents are composed from independently seeded child/woman/man proportions, four head and body styles, three leg styles and four period footwear styles. The simulation tracks purchases, books, mail, schoolbooks and tools. Residents must reach a food stop and finish eating to satisfy their hunger. Every resident has an address. The three cottages have four rooms each. Six apartment buildings each have 48 rooms and two furnished balconies. The C# simulation controls arrivals, rest, sleep, waking, departures and the light in each room.

The default town has **240 residents and 60 owned vehicles**, with controls up to **300/80**. Residents have seeded identities, occupations, preferences, individualized daily routines, seven changing needs, emotions and relationship histories.

Breakdowns, smoke emergencies, congestion, gatherings, rain you choose and real station arrivals can interrupt plans and spread through witnesses and conversations. The locomotive's physical platform phase is the same C# schedule that enables arrival and boarding affordances. Postal sorting is work at the post office. Letter-deposit gestures occur only at real mailbox goals.

### Follow a resident’s decisions

Select a resident to see their live **Decision journey**, starting with their first plan. The compact graph shows the current plan, its priority, the previous decision when available and progress or travel time when known.

**What might happen next?** shows up to three likely destinations. If Mary is going to the diner, the estimates account for where she’ll be and how hungry she’ll feel after eating. Expand the other choices to see the rest. These chances assume she finishes and is free to choose. A scheduled obligation or an emergency can take precedence.

Choose **Expand** or **Why this choice?** to see up to 16 recorded decisions. The graph opens at the current plan. Scroll up for earlier decisions. Follow the solid arrows across each row and down to the next, or read straight down on a narrow screen. Dashed branches show estimates.

Select a decision to see its explanation below the row. The graph holds your place while the town runs. Choose **Back to live** to follow the newest decision and its forecast again.

A stroll is **Flexible**. Walking to school is **Important**. Residents protect important trips while making progress and allow time for upcoming deadlines. **Critical** plans include evacuation and emergency assistance. See the [intelligence guide](docs/INTELLIGENCE.md#reading-a-decision-trace) for how to read the original probabilities, draws and reasons for changing plans.

### Saved memories

Memories and decision histories are saved to this browser's **IndexedDB** approximately every 30 simulated seconds and when the tab becomes hidden. Returning to the tab resumes the town without advancing through time spent away. After a reload, choose **Continue Maplewood** or go to **Set up town → Saved towns** to restore a particular history, resident profile and town hour. The town rebuilds temporary appointments and parks vehicles safely. Switching seeds from the controls keeps the hour you selected.

A failed write keeps the town open and offers **Retry save**. A failed read protects the original history from overwrites. If two tabs share a town, the older copy stops saving once the other tab has saved. Reload the older tab to pick up the new history. Changing seeds waits for a successful save and prepares the replacement town before switching. The camera stays in place. Older localStorage histories migrate after the database confirms the write.

See [the cognition architecture and algorithms](docs/INTELLIGENCE.md) for the data model, utility scoring, decision priorities, planning, social dynamics and persistence contract.

## Simulation logic

A town starts in [`App.StartTown`](App.razor.cs). Once the canvas exists, `OnAfterRenderAsync` starts the [host](IsometricTownSimulation/Workers/LifeHost.cs). Both the worker and local host use [`TownSimulation.CreateGame`](IsometricTownSimulation/TownSimulation.cs) to build the map. [`Society.Initialize`](IsometricTownSimulation/Residents/Society.cs) connects entrances, assigns homes and links each vehicle to its owner before choosing parking. A saved town restores its memories before the first frame.

### From one frame to the next

The interactive town runs in 0.05-second steps. The local host and a single worker call `TownSimulation.Advance`, which delegates to `Society.Advance`. With extra workers, [`LifeWorker.Advance`](IsometricTownSimulation/Workers/LifeWorker.cs) calls `Society.AdvancePacked`. Both paths use the same step methods below.

```mermaid
flowchart TD
    prepare["PrepareSocietyAdvance<br/>Accumulate time"] --> due{"Step due?"}
    due -->|Yes| beginStep["BeginSocietyStep<br/>Clock and positions"]
    beginStep --> finish["FinishSocietyStep<br/>Decisions and motion"]
    finish --> due
    due -->|No| snapshot["SocietySnapshot<br/>Collect the frame"]
    snapshot --> render["WorkerSnapshots.Encode<br/>Send to the renderer"]
```

Each step starts with one set of positions for everyone. Extra workers can count nearby residents from those positions before [`Society.FinishSocietyStep`](IsometricTownSimulation/Residents/Society.cs) runs the following operations in order.

1. `Fuel.Update` processes the pumps. `IntelligenceWorld.StepSamples` passes observations to `UpdateMinds`, which counts neighbors locally if needed, updates needs and runs decisions that are due.
2. `Recovery.UpdateWorkshop` and `Schedule.Update` run before deliveries, police, gatherings and incidents.
3. `MoveResident` calls `StepResident` for each active resident. After `Pepper.Step`, `RebuildSpatialIndex` gives drivers the updated pedestrian positions.
4. `Breakdowns.Update` runs before each local vehicle takes its turn through `MoveRecovery` or `MoveOwnedVehicle`. `Visitors.Step` moves visiting traffic last.

When no whole step remains, `SocietySnapshot` collects the frame. A paused frame can still reflect edits to the clock or population. [`WorkerSnapshots.Encode`](IsometricTownSimulation/Workers/WorkerSnapshots.cs) encodes a full first frame followed by incremental updates.

### How a resident chooses

[`IntelligenceWorld.UpdateMinds`](IsometricTownSimulation/Intelligence/IntelligenceWorld.cs) updates needs even for inactive residents. Residents on duty or under a service controller can still hear news. For residents free to choose, `Decide` checks these priorities in order and stops as soon as one applies.

| Order | Check in `Decide` | Result |
| --- | --- | --- |
| 1 | `TryEmergency` | Respond to an eligible emergency. |
| 2 | `mind.Partner` | Keep an accepted conversation. |
| 3 | `TryNearbyRelief` | Look for nearby food or urgent rest. |
| 4 | `ProtectGoal` | Keep the current plan if it still merits protection. |
| 5 | `TrySocial` | Try to start a conversation. |
| 6 | `TryChoose` | Score eligible activities, draw one and plan the trip. |
| 7 | `Idle` | Wait until the next decision. |

During replanning, `Evaluate` can run twice. `ProtectGoal` compares alternatives while the resident still holds a reservation. After release, `TryChoose` scores the options again because the old destination must now pass the same travel and response checks as the others.

### Where to change a calculation

| Rule | Method or data to reuse | What stays with the caller |
| --- | --- | --- |
| Setup limits | [`TownSetupOptions.MaxSeed`, `MaxPeople` and `MaxTraffic`](IsometricTownSimulation/Intelligence/TownSetupOptions.cs) | Setup and in-game controls display the limits. `Validate` checks the settings. |
| Original map headcount | [`TownSimulation.ActivePopulation`](IsometricTownSimulation/TownSimulation.cs) | The original map checks again after each clock slice. The interactive town uses household schedules at night. |
| Entrance placement | [`TownSimulation.FindSidewalkCorners`](IsometricTownSimulation/TownSimulation.cs) | Stores and apartments share a block lookup. [Apartment entrances](IsometricTownSimulation/Housing/Neighborhood.cs) adjust for shallow parking bays. |
| Pedestrian clearance | [`SceneGeometry.WalkingPositionClear` and `WalkingPathClear`](IsometricTownSimulation/Geometry/SceneGeometry.cs) | Check standing spots and whole steps with one body radius. [`Society.VehicleBlocksStep`](IsometricTownSimulation/Residents/Society.cs) checks moving vehicles. [`WalkDetours`](IsometricTownSimulation/Transportation/Roads/WalkDetours.cs) reuses both kinds of clearance around obstacles. |
| Decision timing | [`IntelligenceWorld.UpdateMinds`](IsometricTownSimulation/Intelligence/IntelligenceWorld.cs) | Camera distance sets a minimum interval. Duties and physical assignments determine who can respond. |
| Activity scores and chances | [`ActivityEvaluation.Estimate`](IsometricTownSimulation/Intelligence/DecisionMaking/ActivityEvaluation.cs) and [`ActivitySelection.AssignProbabilities`](IsometricTownSimulation/Intelligence/DecisionMaking/ActivitySelection.cs) | `Evaluate` filters destinations. `TryChoose` calls `ActivitySelection.Sample` once for the draw. The inspector reads recorded choices. |
| Directions and distances | [`Point.FromYaw`, `Dot` and `Cross`](IsometricTownSimulation/Geometry/Point.cs) | Movement and collision checks choose their own clearance margins. |
| Junction clearance | [`Maneuvers.JunctionEnd`](IsometricTownSimulation/Transportation/Roads/Maneuvers.cs) | Parking and recovery can extend the check to the end of the route. |
| Parking space overlap | [`ParkingManager.BlockedByAnotherVehicle`](IsometricTownSimulation/Transportation/Parking/ParkingManager.cs) | Trip planners check reservations, bay type and walking distance separately. Initial placement checks only vehicles already placed. |
| Resident and vehicle reports | [`Society.Inspect`](IsometricTownSimulation/Residents/Society.cs) | `InspectResident` reads one [room](IsometricTownSimulation/Housing/Neighborhood.cs). `InspectVehicle` adds road details only for a full report. |
| Event bubble text and icon | [`bubbles` in event-bubbles.js](wwwroot/js/event-bubbles.js) | `draw` picks the entry for the visible event or uses the default pair. |

When changing a shared rule, run the relevant [checks](#checks) and compare `--replay` output before and after. For a cleanup that preserves behavior, all eight snapshot and memory hashes should match.

## Implementation

Start with [`TownSimulation.cs`](IsometricTownSimulation/TownSimulation.cs), the only C# file at the root of the simulation folder. It provides the public API, creates the feature classes and coordinates the simulation clock. Each stateful feature receives its owning town and manages its own state. The native checks extend `TownSimulation` through its `partial` declaration in the test project.

Every C# namespace under `IsometricTownSimulation/` matches its folder. To find `IsometricTownSimulation.Diagnostics.Lens`, open [`Diagnostics/Lens.cs`](IsometricTownSimulation/Diagnostics/Lens.cs). It builds the developer overlays. [`Workers/WorkerDebugCache.cs`](IsometricTownSimulation/Workers/WorkerDebugCache.cs) decides when a worker can reuse one. Nested types include their enclosing type in the filename, as in [`TownStaff.Shift.cs`](IsometricTownSimulation/Employment/TownStaff.Shift.cs).

| Feature folders | What to look for |
| --- | --- |
| [Residents](IsometricTownSimulation/Residents/) | `Society` connects resident decisions to movement. `Courtesy` handles stepping aside for drivers and `Stories` supplies personal accounts. `Resident` and `ResidentPose` hold state and snapshot data. |
| [Animals](IsometricTownSimulation/Animals/) | `Pepper` controls the dog's walks and scent stops. [`DogCompanion`](IsometricTownSimulation/Animals/DogCompanion.cs) holds the dog's state. `DogPose` and `StrayPose` describe the animals in snapshots. |
| [Intelligence](IsometricTownSimulation/Intelligence/README.MD) | Coordinates perception, motivation, [activity decisions](IsometricTownSimulation/Intelligence/DecisionMaking/), planning, social interactions and memory. |
| [Activities](IsometricTownSimulation/Activities/) | `ActivityLocations` connects paths to activity sites, `DailySchedule` assigns appointments and `NightWalks` guides guests home. |
| [Venues](IsometricTownSimulation/Venues/) | `VenueVisits` handles bookings and seating. `Interiors` handles movement inside shops. |
| [Events](IsometricTownSimulation/Events/) | `EventCoordinator` connects incidents to the town. `Moments` lets the viewer find and visit live scenes. |
| [Events/Random](IsometricTownSimulation/Events/Random/) | `Arrest`, `Breakdowns`, `Fight`, `Fire`, `Gatherings` and `Incidents` |
| [Events/Scheduled](IsometricTownSimulation/Events/Scheduled/) | `ScheduledEvents`, the [Saturday program](IsometricTownSimulation/Events/Scheduled/SaturdayProgram.cs), train stops, mail runs, shop hours and the hourly fountain display. `Meals` handles lunch and dinner, and `Deliveries` handles all three supply trucks. |
| [Employment](IsometricTownSimulation/Employment/), [Housing](IsometricTownSimulation/Housing/) | `Workdays` handles shifts, `Homes` manages sleep routines and `Neighborhood` connects home entrances and reports room occupancy. |
| [Services](IsometricTownSimulation/Services/) | [Delivery](IsometricTownSimulation/Services/Delivery/) and [fire](IsometricTownSimulation/Services/Fire/) poses, [`FuelService`](IsometricTownSimulation/Services/Fuel/FuelService.cs) and [`PoliceDispatch`](IsometricTownSimulation/Services/Police/PoliceDispatch.cs) |
| [Layouts](IsometricTownSimulation/Layouts/) | [`TownLayout`](IsometricTownSimulation/Layouts/TownLayout.cs) definitions for buildings, streets, crossings, parking, bike racks, loading stops, gardens and venue seating |
| [Geometry](IsometricTownSimulation/Geometry/), [Rendering](IsometricTownSimulation/Rendering/), [Diagnostics](IsometricTownSimulation/Diagnostics/) | `SceneGeometry` clearance checks, collision shapes, ground marks and debug overlays |
| [Snapshots](IsometricTownSimulation/Snapshots/), [Workers](IsometricTownSimulation/Workers/) | Snapshot data, JSON serialization and worker updates |

[`IsometricTownSimulation.Transportation`](IsometricTownSimulation/Transportation/) groups the town's road traffic, commuting, rail and towing code. For example, [`TownBicycles.TownLayout.cs`](IsometricTownSimulation/Layouts/TownBicycles.TownLayout.cs) defines bike rack locations and [`Bicycles.cs`](IsometricTownSimulation/Transportation/Vehicles/Bicycles.cs) handles how residents use them.

| Transportation namespace | Types |
| --- | --- |
| [`Transportation.Vehicles`](IsometricTownSimulation/Transportation/Vehicles/) | `Bicycles`, `Visitors`, `Car`, `CarPose`, `EnginePose`, `VisitorPose` |
| [`Transportation.Roads`](IsometricTownSimulation/Transportation/Roads/) | `Traffic`, `Maneuvers`, `WalkDetours`, `Lane`, `Node`, `Stop`, `Route` and its nested helpers |
| [`Transportation.Parking`](IsometricTownSimulation/Transportation/Parking/) | `ParkingManager`, `ParkingBay` |
| [`Transportation.Commuting`](IsometricTownSimulation/Transportation/Commuting/) | `Commutes`, `Commute`, `CommutePhase` |
| [`Transportation.Rail`](IsometricTownSimulation/Transportation/Rail/) | `TrainPose`, `TrainSchedule` and its nested `Phase` and `Pose` types |
| [`Transportation.Recovery`](IsometricTownSimulation/Transportation/Recovery/) | `VehicleRecovery`, `Recovery`, `RecoveryPose`, `RecoveryStage` |

The app runs locally in Blazor WebAssembly. C# owns decisions, physical movement and collisions at 20 simulated steps per second. A separate timer requests updates about ten times per second with one request in flight. Three.js interpolates the returned poses between updates. Camera actions go directly to the renderer, and slider changes are batched.

The first snapshot includes the layout, resident appearances, vehicle ownership, apartment addresses and posted hours. Subsequent ordered updates carry full-precision motion, activity poses, signal phases, fuel service, changes to live moments, changed venue and room state, and refreshed developer overlays. The browser caches gesture targets and interpolates motion between snapshots. Extra workers share crowd counts. The owner counts locally when alone or when helpers fail. Startup failure allows main-thread simulation. A failed active owner prompts a reload.

The WebGL scene uses instanced geometry, articulated residents, opening doors, lighting, weather, animated storefronts and moving trains. Unchanged transforms and hidden model parts skip unnecessary work. A paused, stationary view redraws on demand. During the first shower the app compares CPU and WebGPU rain animation. WebGPU needs a usable device and a secure context such as localhost or HTTPS. The CPU handles unavailable or lost devices.

In the browser console, use `maplewood.diagnostics()` for FPS and elapsed simulation time, `maplewood.renderQuality()` for active graphics settings, `await maplewood.lifeMetrics()` for worker timings and update sizes, and `console.table(await maplewood.incidents())` for the bulletin data.

Drivers reserve intersections and parking corridors until the vehicle clears them. Pedestrians can finish a crossing, detour around parked cars or step back inside a blocked doorway. If a density change leaves a car or resident without room to reappear, the simulation finds a safe location or waits. The navigation lens shows the underlying lanes and sidewalks. See the [physical host notes](docs/INTELLIGENCE.md#physical-host-rendering-boundary-and-model-limits) for the collision and journey checks.

At dusk the four clock faces, fountain, station platform, bandstand and Victory Rose Garden light up. Follow a car through a turn and switch to **Rain** to see longer headlight reflections and red taillight streaks. Emergency beacons cast a red glow beside the vehicle. The locomotive lights the track ahead.

[`updateLighting`](wwwroot/js/town.js) calculates the night level once for the town. [`updateLandmarkLighting`](wwwroot/js/world.js) applies it to the landmark materials. After [`life.animate`](wwwroot/js/life.js) positions the vehicles, [`vehicle-reflections.js`](wwwroot/js/vehicle-reflections.js) projects their lit lamps onto the road and rail boundaries recorded when the town was built. The reflections share a single draw call.

On supported GPUs the renderer prepares night lighting shaders in the background. Lettering uses high-resolution canvas textures, with multisampling where the device and quality budget allow. Place names and story text use browser text. The **Aa** labels are useful at distances where individual storefront signs occupy only a few pixels.

### North End checks

The North End groups static objects with different paint colors into shared draw calls by area. A check against all 10,764 source meshes verified their geometry, transforms, colors and shadow flags. The expanded scene went from 466 static batches to 252. At 1280 × 800 on an RTX 4090, the expanded view used 2,321 draw calls before grouping and 1,674 afterwards. Three uncapped Chrome samples per version measured 56.6–57.0 FPS before grouping and 58.8–66.4 FPS afterwards (medians of 57.0 and 65.4 FPS). Both versions used Auto tier 0 with 4× multisampling, 240 residents, 60 cars and one worker. The 390 × 844 touch viewport averaged 30 FPS at the normal headless frame cap. These short desktop samples do not measure physical phone performance.

`MorningChecks` follows a fresh town from 6 to 10 AM. It checks both morning deliveries and how many households are waking up, counts moving commuters, verifies that cyclists are visible on their bicycles and compares the clock to elapsed simulation time.

`MovingNightChecks` runs from 11:36 PM to the first edition using the visible clock controls. It checks that midnight preserves the piano performance, last call has its own live event, four animals arrive, children are inside by 3 AM and the newspaper presses start. `ScheduleChecks` covers the held 2 AM shortcut and its exterior Visit with both the worker and the local fallback.

### Residential expansion and room rendering

The 20 cutaways share the town camera. New furniture is assembled on first inspection and grouped by shape and paint. The 288 apartment plans use a separate camera with one furnished unit in memory at a time. The town continues running in the background and reuses its WebGL context. While an apartment fills the screen, the renderer skips town instance uploads. Rigid character and wheel details inherit the full motion of their joints without rechecking each part's local transform every frame.

A paired check compared the original town at `4075f27` with the expansion during development. These are medians of three alternating five-second samples per version after warmup in uncapped Chrome, using AOT, one worker, Auto quality, 240 residents, 60 vehicles and clear weather. Both views ran on desktop hardware. The phone row measures a touch viewport, so it does not predict performance on a phone GPU.

| View | FPS before → after | 95th percentile frame gap | Simulation seconds per second |
| --- | --- | --- | --- |
| Desktop 1280 × 800 | 83.6 → 82.6 | 13.8 → 14.1 ms | 1.007 → 1.005 |
| Touch 390 × 844 | 94.6 → 99.9 | 12.4 → 11.7 ms | 0.988 → 0.998 |

### Routing, cognition and rendering measurements

The following checks compare the current engine against a fresh run of `a035818`. At 2 PM with seed 2046, each native run warmed up for 400 steps, then measured managed allocation over 1,000 steps with a complete snapshot each time. These are cumulative allocations on the simulation thread. They vary slightly between runs.

| Residents / cars | Before | After | Reduction |
|---|---:|---:|---:|
| 300 / 80 | 280.7 MiB | 251.5 MiB | 10.4% |
| 240 / 60 | 240.8 MiB | 217.8 MiB | 9.6% |
| 120 / 30 | 142.6 MiB | 130.9 MiB | 8.2% |
| 0 / 0 | 56.3 MiB | 56.3 MiB | 0.0% |

All eight snapshot and memory hashes matched. The route checks compare indexed lookups and projections against independent reference calculations, including reverse parking, repeated points and boundary contact.

With four workers, caching gestures locally eliminated a median 129 pose jobs per five seconds. In three runs of each path, desktop frame rates were 79.7 and 78.9 FPS, and the touch viewport measured 90.4 and 91.8 FPS. Crowding wait time changed by less than 0.02 ms per step in both views. The main benefit was removing the extra messages and duplicate animation logic.

When workers are unavailable, the main thread now uses the same compact packets as the worker. In three rounds of 30 paired AOT requests per viewport, all decoded results matched a full snapshot at the same instant. Median round averages for a zero-step snapshot, including transfer and decoding, went from 10.36 to 1.53 ms on desktop and from 11.43 to 1.73 ms in touch emulation. The largest regular packet was 33,960 bytes. Starting another town still sends a complete first snapshot.

Limiting matrix uploads to the changed range cut the typical desktop transfer from 1,075 to 597 KiB per frame. Grouping compatible paint colors reduced draw calls from 1,674 to 1,443 but brought transfers up to 619 KiB. Preparing animated batches still cost about 4.6 ms per frame, so the renderer now shares geometry for the rigid parts of faces and eyes. This removes four transforms per head without changing triangle count, head motion or close-up detail.

The first-shower test selected CPU rain in all three Chrome runs. Median CPU time was about 0.008 ms per update, compared with 2.28 ms for WebGPU dispatch and readback. Both paths still upload to WebGL. The town keeps the automatic device check. The measured CPU cost did not justify a new rain shader.

#### End-to-end AOT results

Each entry shows the baseline and final medians from three five-second runs in uncapped headless Chrome after warmup. Both versions used Auto quality, clear weather, 240 residents, 60 cars and 1× speed. The touch viewport used desktop hardware. Compare the two versions within each row because Auto chose different effects tiers across views.

| View and workers | FPS | Frame gap p95 / p99 (ms) | Simulated seconds per second | Simulation ms per step | Draw calls | WebGL updates (KiB/frame) |
|---|---:|---:|---:|---:|---:|---:|
| 1280 × 800, 1 | 78.6 → 83.0 | 14.4 / 28.3 → 13.9 / 15.5 | 0.995 → 0.987 | 2.53 → 2.40 | 1,674 → 1,446 | 1,075 → 563 |
| 1280 × 800, 4 | 79.7 → 85.4 | 14.3 / 16.2 → 13.4 / 14.0 | 0.996 → 0.988 | 2.55 → 2.37 | 1,674 → 1,446 | 1,137 → 586 |
| 390 × 844 touch, 1 | 90.3 → 95.6 | 13.0 / 14.2 → 12.2 / 13.1 | 0.997 → 0.997 | 2.57 → 2.37 | 1,077 → 925 | 1,084 → 562 |
| 390 × 844 touch, 4 | 90.4 → 96.7 | 13.0 / 13.8 → 12.0 / 12.6 | 0.996 → 1.007 | 2.60 → 2.41 | 1,077 → 925 | 1,126 → 590 |

The desktop baseline had variable long frames, especially at the 99th percentile. Simulation pace stayed within 1.2% of baseline in all four comparisons. One trade-off was higher short-term JavaScript heap activity. With one worker, positive heap changes summed over five seconds rose from 234 to 262 MiB on desktop and from 221 to 258 MiB in touch emulation. Median heap drops went from seven to eight. These samples include the extra rendered frames and do not measure retained memory.

### Earlier fixed-step allocation checks

The town reuses buffers for resident observations, vehicle observations and worker input. Needs, emotions and reservation expiry times are stored as values. Inactive residents' needs still change, and an errand assigned while inactive is released on the next tick. Walkers check nearby vehicles directly against the street grid. The renderer, external callbacks and saved towns retain independent data.

These figures compare cumulative managed allocations on the native .NET 11 simulation thread before (`e92955c`) and after optimization. Each case used seed 2046 at 2 PM, 400 warmup steps and 1,000 measured steps of 50 ms, including a fresh snapshot at every step. The garbage collector can reclaim this memory during the run.

| Residents / cars | Before | After | Reduction |
|---|---:|---:|---:|
| 300 / 80 | 376.2 MiB | 276.8 MiB | 26.4% |
| 240 / 60 | 326.1 MiB | 237.8 MiB | 27.1% |
| 120 / 30 | 222.1 MiB | 141.3 MiB | 36.4% |
| 0 / 0 | 128.7 MiB | 56.3 MiB | 56.3% |

All eight replay hashes matched across the two builds. Each hash combines 600 serialized town snapshots and six memory exports over 6,000 steps.

With both versions published using AOT, median simulation time in Chrome fell from 3.00 to 2.78 ms per step (7.2%). Serialization stayed near 0.31 ms per step. The frame rates overlapped across runs, with medians of 79.2 and 79.7 FPS and a 95th percentile frame gap of 14.3 ms for both versions. Each version ran three uncapped 10-second samples after a three-second warmup at 1280 × 800 on an RTX 4090, with Auto tier 0, one worker, 240 residents, 60 cars and 1× speed.

The separate Efficient graphics check used one worker and a single 3.5-second sample per setting. At 300 residents, 80 cars and 4× speed, simulation time fell from 3.13 to 2.73 ms per step. Both builds sustained 3.99× speed, with 79.6 FPS before and 78.4 FPS after. With no active residents or cars at 1× speed, simulation time fell from 0.61 to 0.43 ms per step.

### Release AOT measurements

The town spent 56% less time per simulation step and 86% less time serializing worker snapshots in the AOT version. The desktop frame rate changed little. Both versions kept up with 1× speed.

| Metric | Interpreted Release | AOT Release |
|---|---:|---:|
| Simulation per step | 6.68 ms | 2.97 ms |
| Serialization per step | 2.18 ms | 0.31 ms |
| Frames per second | 79.0 | 80.1 |
| 95th percentile frame gap | 14.3 ms | 14.1 ms |
| Local page ready | 3.58 s | 3.24 s |
| WebAssembly files, raw | 7.40 MiB | 22.82 MiB |
| WebAssembly files, Brotli | 2.32 MiB | 5.02 MiB |
| Clean publish | 40 s | 3 min 2 s |

Browser figures are medians of three uncapped Chrome runs per version. Each timed sample lasted 10 seconds after a three-second warmup. Tests used a fresh browser profile, 1280 × 800, RTX 4090, Auto tier 0, 4× multisampling, 240 residents, 60 vehicles and one worker. Startup used uncompressed files over localhost. The size rows total the 39 published `_framework/*.wasm` files and their `.br` counterparts. A larger download can slow first visits over a network.

A single 390 × 844 touch viewport check on the same desktop measured 6.55 vs. 3.01 ms per simulation step and 91.8 vs. 91.4 FPS. This measures mobile layout in Chrome emulation. Actual phone performance will vary.

In the separate Efficient graphics stress test at 300 residents, 80 cars, one worker and 4× speed, simulation cost fell from 6.55 to 3.11 ms per step. The town advanced at 3.91× vs. 4.00× while rendering at 82.2 vs. 79.1 FPS. These single 3.5-second samples show that faster simulation does not guarantee higher FPS.

The builds used SDK 11.0.101 on Windows with the same workload and separate artifact directories. The first local Release build took 7 min 26 s to compile 204 assemblies. Publishing directly compiled 39 after trimming.

### Earlier Release measurements

The table records the earlier performance pass, before the North End expansion, against commit `6f377a0`. The browser comparison used 1280 × 800 headless Chrome on an RTX 4090 at 240 residents, 60 vehicles and 1× speed. Both builds used full visual effects. The previous build used its default four workers. The updated build includes venue visits, signal hardware and lighting, and used one worker with startup tuning disabled.

| Measurement | Before | After |
| --- | ---: | ---: |
| Managed allocations in 1,000 native steps at 300 residents and 80 vehicles | 507 MB | 398 MB |
| Mean simulation and serialization time per update in the browser run | 55.5 ms | 29.4 ms |
| Frames per second with Chrome's frame limit disabled | 66.7 | 61.9 |

The new run advanced 1.002 simulated seconds per real second. Simulation and serialization took less time, while the more detailed scene rendered fewer frames in this uncapped sample. A 390 × 844 touch viewport on the same desktop averaged 30 FPS with Chrome's usual headless frame limit and Auto at tier 1. Physical phone performance will vary. In the full-density worker transport test the first snapshot was 174,032 bytes and the largest of the next 100 ordinary updates was 35,578 bytes.

## Checks

### Native .NET

Run a focused suite from the repository root. Replace `--intelligence` with another option below, or omit the final `-- --intelligence` for the combined regression suite.

```sh
dotnet run --project Tests/TownChecks.csproj -c Release -- --intelligence
```

| Option | What it checks |
| --- | --- |
| `--setup` | Seed replay, distribution shapes, preview probabilities, first-frame equivalence and saved profile restoration |
| `--intelligence` | Decisions, conversations, event sharing and retention, stories, inactive residents, persistence, train phases and fountain timing |
| `--decision-lifecycle` | Decision types, continuing commitments, linked conversations, interruptions and restored history |
| `--decision-journey` | [Mary and Arthur’s recorded histories](Tests/Fixtures/), replacement links, probability totals and deterministic replay with and without inspection |
| `--commitments` | Priorities, final approach protection and conditions that can interrupt a plan |
| `--cargo` | Fallen cargo frequency, tool availability, response timing, backup volunteers, forecasts and saved calls |
| `--forecast` | Estimates after eating, scheduled hours, train timing, compact and expanded reports, and unchanged random draws |
| `--decision-days` | One day per seed from 1946 through 1950, reporting outcomes by priority and activity. Append a seed to run just that day. |
| `--decision-capacity` | Save and reload 9,600 decisions with 57,600 individual utility breakdowns under the existing size limit |
| `--station` | Platform opportunities, selections and physical attendance across 20 train stops with two seeds |
| `--activities` | Hours, rain, exclusive seat and equipment use, physical arrivals, meals and save restoration |
| `--traffic` | Cottage gates and sidewalks, morning commutes, parking at work, return trips, vehicle clearance, signals, prolonged waits, bicycle racks, detours and interrupted rides |
| `--visitors` | Outside routes in both directions, road safety, traffic controls and resetting the clock |
| `--deliveries` | All three supply trucks, variable crate counts, owners, departures and held time |
| `--emergencies` | Engine departure order, blocked approaches, evacuation clearance, rescue at all six courts, pedestrian impacts, recovery and the closing crowd |
| `--manual-fires` | Six consecutive player-started fires with normal traffic and random events disabled |
| `--incident-day 1` | One day of collisions, fires and studio classes. Use 0 or 3 to check other frequencies. |
| `--gatherings` | Group assembly, conversation, news, social connections and dispersal |
| `--morning` | Default 6 AM start, morning deliveries, occupied homes, staggered departures and rush hour at 1× |
| `--pepper` | Morning walk, independent strides, safe crossings, sniffing, marking, catch-up and clock changes |
| `--workdays` | Shop preparation, Ott’s Bar cleanup, postal sorting and nine residential deliveries |
| `--tow` | Two simultaneous calls, hood checks, towing clearance, garage doors, paused and held clocks, owner collection and density changes |
| `--service` | Two seeded runs with occupied cars, a present mechanic, completed fills, onward trips and closing time |
| `--night` | Household lights, balconies, cinema, press, mail, ordinary bar service, natural and staged last call, and sidewalk and noon recovery |
| `--overnight 1946` | A full day at 300 residents and 80 cars, with overnight headcounts, lamp changes and foot travel. Add `--incidents` to include random incidents. |
| `--saturday` | School attendance, recess and return, lunch and dinner, rain, dismissal and the quartet’s trip and full performance |
| `--police` | Shifts, wagon dispatch and boarding, actual Ott’s Bar rounds, booking, custody and release |
| `--disputes` | Grievances, a naturally occurring fight, the subsequent booking and migration of old general store appointments |
| `--incidents` | 1,000 seconds of random events, then time for the remaining owners to collect their cars. Checks each repair against its incident and the mechanic’s memory. |
| `--society` | Two 900-second runs at 300 residents and 80 vehicles, including journeys, clearance, congestion, density changes and reload |
| `--neighborhood` | District bounds, school, playground, shops, carrying, apartments and lights. Append an older save path to check migration |
| `--workers` | Serial and parallel parity, delayed callbacks, retained snapshots, fallback, compact updates and overlay refresh |
| `--replay` | Snapshot and memory hashes for seeds 1946 and 2046 at all four densities |
| `--allocation` | Managed bytes allocated in 1,000 steps at 300/80, 240/60, 120/30 and 0/0 |
| `--engine output.json` | Native workload timings, state hashes and a companion memory export |

### Browser

The headless harness uses the .NET Playwright package and installed Chrome by default. Set `TOWN_BROWSER` to another installed Chromium channel such as `msedge` if needed. From the repository root, publish and prepare a fresh static build before testing it.

```sh
dotnet publish IsometricTownSimulation.csproj -c Release -o bin/town-publish
dotnet run --file .github/scripts/PreparePages.cs -- "$PWD/bin/town-publish" /
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot --setup
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot --setup --mobile --local
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot --storage TownStorageChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot ExperienceChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot OccupantChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot --compact --local OccupantChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot JourneyGraphChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot --compact JourneyGraphChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot --local JourneyGraphChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot --compact --local JourneyGraphChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot --mobile ExperienceChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot --landscape ExperienceChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot --tablet --local ExperienceChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot --storage
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot RenderQualityChecks NightShadowChecks DayNightLightChecks InteractionChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot RearLightingChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot WorkerSnapshotChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot --local LocalSnapshotChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot LifeWorkerChannels
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot AnimatedBatchChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot --uncapped FrameCosts
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot --uncapped --mobile FrameCosts
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot --gpu RainCosts
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot MomentChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot --mobile SaturdayChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot DeliveryChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot ExpansionChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot FireChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot InteriorChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot --mobile InteriorChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot RoomLifeChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot --mobile NightWalkChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot --landscape --local MomentChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot LifeAnimationChecks WindChecks TownLifeChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot PepperChecks StrayChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot --compact ScheduleChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot --compact --local ScheduleChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot --mobile AddressChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot --tablet PlaceNameChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot NightlifeChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot --mobile MovingNightChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot MorningChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot StaticPaletteChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot LetteringChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot PerformanceChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot --benchmark --gpu --tune
```

Pass fixture names from `Tests/` without the `.js` extension. The harness opens a fresh browser context for each invocation, which keeps the `ExperienceChecks` save and seed tests separate from your town. With no fixture name it checks startup. Desktop is the default. The touch viewports are 320 × 568 for `--compact`, 390 × 844 for `--mobile`, 844 × 390 for `--landscape` and 820 × 1180 for `--tablet`. Use `--local` to exercise the main-thread fallback or `--storage` to check save conflicts and recovery in two tabs.

`FrameCosts` measures five seconds of ordinary rendering after a 2.5-second warmup with one and four workers. Use `--one-worker` to isolate the renderer. The fixture records actual WebGL array-buffer updates, animation and batching time, and the 95th and 99th percentile frame gaps. Heap growth sums positive changes in Chrome's main-page heap samples. Drops can indicate garbage collection. Neither figure measures total JavaScript allocations or worker memory.

`--benchmark` measures rendering, frame gaps and simulation pace after warmup. It reports simulation and serialization time per step when worker metrics are available for the same workload. `--gpu` permits WebGPU, and `--tune` enables automatic worker selection. Leave both off for repeatable comparisons with `PerformanceChecks`, which varies density, speed and worker count.

To repeat the AOT comparison, publish twice with separate `--artifacts-path` and `-o` directories. Pass `-p:RunAOTCompilation=false` only for the interpreted version. Prepare both with `PreparePages.cs` and the same base path. Run `--uncapped --benchmark` three times per version, then run `--uncapped --mobile --benchmark` and `--uncapped PerformanceChecks` once each. The `--uncapped` flag asks Chrome to disable the frame rate limit and vertical sync.

## Third-party software

Three.js **r180 / 0.180.0** and its required examples modules are vendored under `wwwroot/vendor/three`, unchanged, under the MIT license. See [the preserved license](wwwroot/vendor/three/LICENSE). Blazor runtime and development server dependencies are Microsoft's .NET packages listed in `IsometricTownSimulation.csproj`.
