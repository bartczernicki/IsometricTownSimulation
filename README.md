# Summer of '46

A living, procedural miniature of Maplewood, USA, on August 17, 1946.

## What's new

**December 13, 2026**

- June's Diner is now Zofia's Diner.
- Town Controls have circled help icons explaining every setting, including Life Workers.
- Kamila Elementary School has a new sign, and Iza's Playground adds a swing, slide, sandbox and sign.

## Run

Requires the **.NET 11 SDK**. No Node, npm, JavaScript build step, external assets, or paid dependencies.

```sh
dotnet run --urls http://localhost:5186
```

Open **http://localhost:5186**. The first run restores Microsoft's Blazor WebAssembly packages. All runtime graphics modules, fonts (system fonts), signs, and textures are local; nothing is loaded from a CDN.

```sh
dotnet build
dotnet run --project Tests/TownChecks.csproj
dotnet publish -c Release
```

The published `wwwroot` is a static Blazor WASM application. Serve it over HTTP with a fallback to `index.html` and the proper WebAssembly MIME type.

### GitHub Pages

In the repository, open **Settings → Pages**, then set **Build and deployment → Source** to **GitHub Actions**. After these files are on `main`, run **Actions → Deploy town to GitHub Pages → Run workflow**, or push to `main`. The deployment job links to the live site (by default, `https://bartczernicki.github.io/IsometricTownSimulation/`).

The workflow uses the SDK in `global.json` to publish Release and uploads only the published `wwwroot`. It uses the Pages base path and copies an uncompressed worker runtime alias from that publish's static asset manifest. Local `dotnet run` still serves `/` without these changes; town saves stay in the browser origin where they were created and do not transfer from localhost to Pages.

## Explore

- Drag to orbit, scroll/pinch to zoom, right-drag or two-finger drag to pan.
- Click a building, vehicle, or neighbor for its story. Follow a moving agent or take a closer look at a building.
- The bottom camera dock visits the square, Main Street, and railway; the house button restores the overview.
- Adjust the hour, optionally run the full day cycle, set clear/cloudy/rainy weather, vary simulation speed and agent density, pause, or turn on cinematic orbit.
- **Render detail** defaults to Full. Efficient is reversible and lowers render resolution to 75%, disables ambient occlusion, and caps shadow maps at 1024; it does not change the simulation.
- Collapse the controls with their heading or the top-right menu button.
- Each Town Controls setting has a circled **i**: hover for help, or use click, tap, Enter, or Space to keep it open. Dismiss with **Got it**, Escape, or a click elsewhere. On narrow screens help expands inside the scrolling menu instead of covering other controls.
- Expand **The artificial society** to set the seed, behavioral randomness, sociability and event frequency, or inspect navigation, traffic, relationships, perception, occupancy, intentions and information propagation.
- Set **Life workers** from 1 to 8 (default 4). The count includes the simulation owner; additional workers share crowding calculations. GPU compute status appears in the controls.
- Select a resident or their vehicle for live needs, personality, utility probabilities, behavior-tree state, GOAP steps, commitments, relationships and memories. Vehicle reports also show the actual owner, occupants, route and parking reservations.

## Artificial society

The playable road network spans **94 × 109 world units (10,246 square units)**. One additional full-width block row (66–86) has been removed from the previous 94 × 129 compact town; downtown and the railway are unchanged. The school district includes Kamila Elementary School, Iza’s Playground, Parker’s Fresh Market, a Carnegie reading room, a farmers’ cooperative, six apartment courts and a pocket memorial garden. School and market share the retained block; the playground and civic storefronts line the opposite sidewalk. The district camera button brings the neighborhood into view. The playground keeps the former hall’s saved site ID and sidewalk stand, but is an outdoor social destination.

Residents are composed from independently seeded child/woman/man proportions, four head and body styles, three leg styles and four period footwear styles. Purchases, books, mail, schoolbooks and tools have authoritative carried-item states. A hungry resident who notices an available nearby food store can interrupt an errand, physically enter, spend time purchasing/eating and leave with a bag. Apartment entry, dwell, departure, individualized sleep duration and each occupied window’s lamp come from C# snapshots; empty and sleeping rooms stay dark rather than lighting randomly at sunset.

The default town has **240 residents and 60 owned vehicles**, with controls up to **300/80**. Residents have seeded identities, occupations, preferences, individualized daily routines, seven changing needs, emotions and relationship histories. Softmax utility choices feed a hierarchical behavior tree and bounded GOAP search; timed commitments, social acceptance, greeting phases, cooldowns and executable semantic affordance effects prevent a collection of unrelated animation scripts.

Breakdowns, smoke emergencies, congestion, gatherings, passing showers and real station arrivals can interrupt plans and spread through witnesses and conversations. The locomotive's physical platform phase is the same C# schedule that enables arrival and boarding affordances. Postal sorting is work at the post office; letter-deposit gestures occur only at real mailbox goals.

Versioned C# memories and decision histories are stored locally in **IndexedDB**, separately for each seed. Older localStorage histories migrate only after a confirmed database write. Reload preserves cognition and elapsed time, not in-flight physical journeys; vehicles restart safely parked. District and apartment IDs stay stable, so saved goals use their new entrances. Incidents beyond the retained northern courtyard extent stay in history as resolved and no longer generate trips. Current UI controls remain authoritative. Failed reads/imports do not overwrite the saved history, and a seed switch stages its replacement world before committing it.

See [the cognition architecture and algorithms](docs/INTELLIGENCE.md) for the data model, utility scoring, behavior tree, planning, social dynamics and persistence contract.

## Implementation

**C# / .NET 11:** Blazor UI and all authoritative society decisions, seeded random streams, fixed 20 Hz physical ticks, staggered cognition, spatial hashing, camera-distance decision LOD, cached A* walking/directed-lane routes, personality-based Intelligent Driver Model dynamics, intersection reservations, pedestrian yielding, managed curb spaces and owner-linked walking/boarding/driving/parking/exiting. Physical clearance uses kind-specific oriented vehicle bodies. Walking completes admitted crossings and reaches its graph approach before replanning. A compact snapshot crosses JS interop at about 10 Hz; JavaScript is presentation and storage transport, not a second agent simulation.

The default four independent .NET Web Worker runtimes comprise one exclusive simulation owner and three helpers that calculate exact per-step crowding for resident needs from immutable observations. Helpers also calculate animation poses. The owner alone commits state, in a fixed order; one worker means owner-side crowding. Workers exchange messages, so shared-memory WASM threads and cross-origin isolation are not required. If startup fails, the town runs on the main thread; helper failure falls back to owner-side crowding and local animation. An active owner failure stops the simulation and asks for a reload: saved cognition can be restored, but in-flight physical trips restart.

Crowding helpers receive only coordinate/flag triples and use eight-unit spatial cells for exact four-unit radius queries, capped at nine neighbors. They do not deserialize identities, clothing or motion strings. Direct `MessageChannel` links keep helper request/results off the rendering thread; pool epochs reject stale failure notices and replaced owners release their ports. Physical spatial-index buckets are reused at both existing tick boundaries. These changes preserve decision order and seeded memory; `--workers` checks serial/helper parity and `--engine <output.json>` measures identical-layout workloads and final state hashes. `maplewood.lifeMetrics()` reports cumulative owner simulation, helper-wait and snapshot-serialization times; helper wait includes message transport and scheduling, not just calculation.

**Three.js / WebGL:** procedural hollow storefronts with reactive opening doors, rounded period sedans and shorter two-door coupes, canvas-painted signs and brickwork, articulated model presentation and letter-deposit gestures, interpolated movement, orthographic OrbitControls, animated trees/flowers/laundry, steam, fountain jets and watering droplets, birds, eased locomotive arrivals/departures, neon, rain and reflective puddles. Shared static and dynamic instancing batches repeated parts, and invisible instances are excluded from draw counts. Physically based materials, soft directional shadows, screen-space ambient occlusion on desktop, ACES tone mapping, and restrained bloom supply the miniature finish.

When a usable WebGPU device is available, a compute shader updates 1,800 rain particles and asynchronously reads them into the Three.js geometry. This is separate from WebGL rendering and does not offload C# cognition. Unavailable, software-fallback or lost devices use the CPU rain animation instead. WebGPU requires a secure context, such as HTTPS or localhost; GPU readback has overhead and is not a guaranteed speedup.

Animated instancing uses one parent-first traversal to propagate visibility and changed transforms, instead of rescanning ancestors for every material batch. Unchanged local matrices and instance uploads are retained; hidden subtrees invalidate their compacted slots once and are skipped until they return. The sun's shadow map updates once per lit frame and is reused by the SSAO normal pass; its update is skipped only while the sun has exactly zero intensity. Zero-intensity street lights are excluded from daylight shading. Shared rounded geometry retains identical triangles and vertex attributes while indexing duplicate vertices; apartment state, static environmental animation and story lookups avoid repeated per-frame or linear-scan work. Snapshot JSON uses a source-generated serializer, and unchanged walking destinations reuse their exact nearest-node result.

Two matched local Chrome runs (1440 × 1000, clear afternoon, 300 residents/80 cars, four workers, warmed foreground, 12 seconds each) reduced main-thread task time per rendered frame from **9.63 to 6.78 ms** (about **30%**). Batch preparation median fell from 4.8–4.9 to 2.2–2.4 ms; draw calls fell from 2025 to 1584 by eliminating duplicate shadow work. These are desktop measurements, not a guarantee for other hardware. `Tests/AnimatedBatchChecks.js` contains browser fixtures for exact instance matrices, visibility/slot transitions, unchanged uploads and identical framebuffer pixels when reusing shadows.

The life simulation reuses read-only plan views and unchanged intent narratives without changing saved memory or decisions. A native 1,000-tick 300/80 allocation check fell from approximately 725 MB to 523 MB across the allocation optimizations; `dotnet run --project Tests/TownChecks.csproj -c Release -- --allocation` repeats that measurement, and `--replay` checks deterministic snapshots and memory. These allocation results are not a browser frame-rate measurement.

Congested intersections alternate bounded vehicle batches and pedestrian admission. Existing crossers finish before a vehicle enters; drivers stop upstream of the crosswalk, need a clear outbound lane, and keep the junction reserved until their actual model clears it. Entrances connect only to their own sidewalk block. Cars spawn and park mid-block. Density changes relocate unsafe returning cars (or defer them until a safe space opens) and return obstructed crossers to the sidewalk; newly visible models snap to their safe simulation pose without changing ordinary shop-entry interpolation. Picking accepts only single primary taps/clicks, not pinches, drags, or cancelled gestures.

Parking maneuvers reserve their full swept-body corridor. A departure overlapping its first stop and a final intersection/parking exit are admitted atomically, so an opposing curb maneuver cannot trap a driver holding the junction. Final-stop detection uses the actual stop instance, not a junction ID that may recur on a legal circuit. Only a claimed merging movement asks traffic to yield; tight bays do not overshoot toward a neighboring space. Stationary-car walking detours stay on pavement. A resident already trapped on the roadway can retreat to a body-safe curb refuge, with clearance rechecked on every physical step; admitted crossers still finish their crossing. Blocked shop exits step back inside before retrying. The navigation lens displays the actual directed lane offsets and walking graph.

A curb arrival within five centimeters of its target completes at the current collision-safe pose; it never pushes through a resident or snaps the vehicle to force an exact endpoint.

Corridor reservations use exact swept-body separating-axis tests over the physical route segments, including both vehicles’ movement axes. This prevents a passing vehicle from occupying a gap between future samples. Body-safe pedestrian refuges use exact segment clearance and accepted movement all the way to the curb, rather than stopping a few centimeters short. A genuinely obstructed admitted crosser can safely retrace the admitted segment while retaining crossing protection until reaching the sidewalk.

Run `dotnet run --project Tests/TownChecks.csproj -- --neighborhood` for exact compact bounds, reproducible composed bodies, hungry-store purchase and carrying reload, school/market doorway journeys, district crossings, apartment entry/sleep/lights/exit, and full-density physical clearance. Append the path to a save from the previous expanded layout to check history migration.

Run `dotnet run --project Tests/TownChecks.csproj -c Release -- --workers` for partitioned crowding edge cases, deterministic parallel/serial simulation and memory parity, and serial fallback.

The town is stylized rather than a historical reconstruction. Rain uses physically based wet surfaces and metallic puddles, not expensive ray-traced or planar mirror reflections. Steam and exhaust use lightweight instanced particles. The train runs on a model-railway loop with a station dwell. Ambient occlusion is disabled on narrow screens, and pixel ratio and shadow resolution are capped for mobile performance.

The native suite retains the original 24-car/72-person town regression. Production uses the autonomous society. `--society` checks 900 simulated seconds at 300/80 for both seed 1946 and seed 2046 at 14:00 with events disabled. It verifies same-owner boarding/driving/parking/exiting, unchanged-goal final walking arrivals continuing in the last 300 seconds, body clearance, density retirement/restoration, memory reload and debug lenses. A three-minute congestion budget and absence of unfinished two-minute waits distinguish a cleared busy queue from a stale journey; the actual worst wait is reported, not hidden. `--incidents` checks actual same-incident repairs before expiry. Native throughput is not a browser FPS measurement; high-DPI rendering and 4× simulation are more demanding, and no physical-phone performance guarantee is implied. This build uses standard WebAssembly, not AOT.

## Third-party software

Three.js **r180 / 0.180.0** and its required examples modules are vendored under `wwwroot/vendor/three`, unchanged, under the MIT license. See [the preserved license](wwwroot/vendor/three/LICENSE). Blazor runtime and development server dependencies are Microsoft's .NET packages listed in `Americana.csproj`.
