# Performance measurements

[Summer of '46](../README.md) · [Developer guide](DEVELOPMENT.md) · [Run the benchmarks](TESTING.md#benchmarks)

These measurements come from several stages of development. Compare runs within each section, where the hardware, workload and build settings are described together.

## Routine decisions and clock changes

The budget was at most 5% more simulation time per step compared with
`33546a9`. The medians below come from five paired runs on each build.
The order of the builds alternated between pairs. Both used the same seeds,
initial settings and times. New choices and reconstructed traffic change
which journeys actually take place.

| Workload | Before ms/step | After ms/step | Change | Frame gap p95 before → after | Speed before → after |
| --- | ---: | ---: | ---: | ---: | ---: |
| Native, 300 residents and 80 vehicles | 0.8497 | 0.8011 | −5.7% | — | — |
| Chrome, 240 residents and 60 vehicles, 1× | 0.566 | 0.563 | −0.5% | 10.4 → 10.3 ms | 1.00× → 1.00× |
| Chrome, 300 residents and 80 vehicles, 4× | 0.427 | 0.426 | −0.2% | 8.0 → 8.4 ms | 3.99× → 3.99× |
| Same 4× town with a sampled decision open | 0.439 | 0.447 | +1.8% | 8.4 → 9.5 ms | 3.95× → 4.03× |

An earlier three-pair check measured +5.8% at 4× with the graph closed.
The engine now calculates a resident’s walking rhythm only when needed
and copies complete observations in ID order in one pass. Partial and
reordered frames still use the individual validation path. All eight replay
hashes matched the build immediately before these optimizations.

The native .NET 11 Release `--engine` run used seed 2046 at 2 PM with
incidents off and 2,000 steps after warmup, including a snapshot each step.
Snapshot creation by itself rose from 0.116 to 0.127 ms. Total allocation
on the simulation thread went from 118,129 to 118,940 bytes per step (+0.7%).
The separate 1,000-step `--allocation` run with incidents on went from
113.85 to 120.97 MB (+6.3%) at 300/80, 102.86 to 100.22 MB at 240/60,
77.30 to 79.60 MB at 120/30 and 60.47 to 60.33 MB at 0/0.

The [browser checks](TESTING.md#benchmarks) used Release AOT, WebGL, uncapped
Chrome at 1280 × 800 on an Apple M5 Max with one simulation worker. Each
1× sample ran for 10 seconds on Auto tier 0 after a three-second warmup.
Both 4× samples used Efficient quality for 3.5 seconds after half a second
of warmup. Median FPS changed from 117.1 to 118.5 at 1×, 146.4 to 146.0 at
4× and 141.6 to 135.3 with the graph open. At 4× the reported JavaScript
heap changed from 163.3 to 164.5 MiB and from 177.7 to 177.9 MiB with
the graph open. These readings exclude worker and GPU memory.

### Sustained 4× playback

One paired `DayPaceChecks` run per build followed 24 town hours at 300/80
with the usual incidents and automatic saves. Both runs kept all 80 local
vehicles in the simulation and reached save revision 44. The recorded frame
gap at the 95th percentile was 8.4 ms on both builds and the 99th percentile
was 9.2 ms on both.

| Full-day browser measure | Before | After |
| --- | ---: | ---: |
| Actual speed | 4.001× | 4.000× |
| Simulation time per step | 0.548 ms | 0.536 ms |
| Serialization per step | 0.060 ms | 0.062 ms |
| Frames per second | 198.7 | 198.2 |
| Longest frame gap | 94.2 ms | 148.0 ms |
| Gaps over 100 ms | 0 | 1 |
| Largest sampled JavaScript heap | 312.1 MiB | 443.6 MiB |
| Final JavaScript heap | 132.2 MiB | 164.1 MiB |

The heap was sampled every four simulated hours. Garbage collection affects
individual readings. The largest reading on the new build fell to 212.2 MiB
at the next sample. This comparison captures one day per version and cannot
establish the frequency or cause of the longest frame gap.

### Decision coverage

A 24-hour run per seed at 4× used seeds 1946 through 1950 with 240 residents
and 60 vehicles. Sampling each history every five town minutes captured
every decision ID, including choices that later left the graph. Before the
change, 179 of 1,200 residents had no activity draw. Counting only decisions
with at least two options raised that number to 202. After the change all
1,200 made a multi-option choice. This is an observed outcome in these five
towns. Residents have no quota for choices.

In a separate five-day run at 300/80, the simulation recorded 28,830
decisions. Saving and reloading at the end of every day preserved the
individual counts and the IDs in each graph. The fifth save used the
existing compressed format for long histories.

## Activity recall and travel time

The target was at most 5% more simulation time per step relative to `3f3668a`.
All measured medians stayed inside that limit. Each comparison used the same
settings and seed for both versions. Residents can take different routes after
the change, so these runs measure the net effect of the new behavior and its
recorded evidence.

| Workload | Baseline ms/step | With eligibility ms/step | Change | Frame gap p95 before → after | Actual speed before → after |
| --- | ---: | ---: | ---: | ---: | ---: |
| Native, 300 residents and 80 vehicles | 0.8686 | 0.8289 | −4.6% | — | — |
| Chrome, 240 residents and 60 vehicles, 1× | 0.5700 | 0.5725 | +0.4% | 10.5 → 10.6 ms | 1.00× → 1.00× |
| Chrome, 300 residents and 80 vehicles, 4× | 0.426 | 0.421 | −1.2% | 8.9 → 8.7 ms | 3.93× → 3.95× |
| Same 4× town with a sampled decision open | 0.441 | 0.445 | +0.9% | 8.7 → 8.8 ms | 4.03× → 3.97× |

The native .NET 11 Release check used five interleaved `--engine` runs per version.
Seed 2046 started at 2 PM with random events off. Each measured 2,000 steps of
50 ms after warmup, including a snapshot on every step. Median managed allocation
on the simulation thread went from 118,919 to 118,095 bytes per step.
The separate `--allocation` run leaves events enabled and samples 1,000 steps.
At 300 residents and 80 vehicles it allocated 113.51 MB before and 113.61 MB
after (+0.09%). Differences were below 1% at all four tested densities.

The [browser benchmark](TESTING.md#benchmarks) used three interleaved runs per
version on an Apple M5 Max, uncapped Chrome, WebGL, Release AOT, one worker and
a 1280 × 800 viewport. The default town ran for 10 seconds after a three-second
warmup on Auto tier 0. Each 4× window used Efficient quality, a half-second
warmup and 3.5 seconds of sampling. Median FPS went from 113.8 to 110.1 at 1×,
133.5 to 137.2 at 4× and 133.0 to 139.9 with the decision open. Differences
this small can vary from run to run.

At 4× the median reported JavaScript heap went from 165.7 to 158.6 MiB with
the story closed and from 164.4 to 173.0 MiB with a decision open. These
snapshots exclude worker and GPU memory and depend on garbage collection.
The inspector requests Step 1 evidence once per selected decision.

A separate capacity test filled 9,600 decisions with 57,600 scored candidates
and 330,000 eligibility results. The native save used 18,757,043 characters.
Chrome loaded it in 926 ms, inspected a decision and exported it in 1,111 ms,
then reloaded the 18,771,292-character result with the same recorded draws.
This deliberately full history exercises compression. Save and load times are
separate from simulation step timings.

## North End checks

The North End groups static objects with different paint colors into shared draw calls by area. A check against all 10,764 source meshes verified their geometry, transforms, colors and shadow flags. The expanded scene went from 466 static batches to 252. At 1280 × 800 on an RTX 4090, the expanded view used 2,321 draw calls before grouping and 1,674 afterwards. Three uncapped Chrome samples per version measured 56.6–57.0 FPS before grouping and 58.8–66.4 FPS afterwards (medians of 57.0 and 65.4 FPS). Both versions used Auto tier 0 with 4× multisampling, 240 residents, 60 cars and one worker. The 390 × 844 touch viewport averaged 30 FPS at the normal headless frame cap. These short desktop samples do not measure physical phone performance.

## Residential expansion and room rendering

The 20 cutaways share the town camera. New furniture is assembled on first inspection and grouped by shape and paint. The 288 apartment plans use a separate camera with one furnished unit in memory at a time. The town continues running in the background and reuses its WebGL context. While an apartment fills the screen, the renderer skips town instance uploads. Rigid character and wheel details inherit the full motion of their joints without rechecking each part's local transform every frame.

A paired check compared the original town at `4075f27` with the expansion during development. These are medians of three alternating five-second samples per version after warmup in uncapped Chrome, using AOT, one worker, Auto quality, 240 residents, 60 vehicles and clear weather. Both views ran on desktop hardware. The phone row measures a touch viewport, so it does not predict performance on a phone GPU.

| View | FPS before → after | 95th percentile frame gap | Simulation seconds per second |
| --- | --- | --- | --- |
| Desktop 1280 × 800 | 83.6 → 82.6 | 13.8 → 14.1 ms | 1.007 → 1.005 |
| Touch 390 × 844 | 94.6 → 99.9 | 12.4 → 11.7 ms | 0.988 → 0.998 |

## Routing, cognition and rendering measurements

These checks compared the engine at the time of measurement with a fresh run of `a035818`. At 2 PM with seed 2046, each native run warmed up for 400 steps, then measured managed allocation over 1,000 steps with a complete snapshot each time. These are cumulative allocations on the simulation thread. They vary slightly between runs.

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

### End-to-end AOT results

Each entry shows the baseline and final medians from three five-second runs in uncapped headless Chrome after warmup. Both versions used Auto quality, clear weather, 240 residents, 60 cars and 1× speed. The touch viewport used desktop hardware. Compare the two versions within each row because Auto chose different effects tiers across views.

| View and workers | FPS | Frame gap p95 / p99 (ms) | Simulated seconds per second | Simulation ms per step | Draw calls | WebGL updates (KiB/frame) |
|---|---:|---:|---:|---:|---:|---:|
| 1280 × 800, 1 | 78.6 → 83.0 | 14.4 / 28.3 → 13.9 / 15.5 | 0.995 → 0.987 | 2.53 → 2.40 | 1,674 → 1,446 | 1,075 → 563 |
| 1280 × 800, 4 | 79.7 → 85.4 | 14.3 / 16.2 → 13.4 / 14.0 | 0.996 → 0.988 | 2.55 → 2.37 | 1,674 → 1,446 | 1,137 → 586 |
| 390 × 844 touch, 1 | 90.3 → 95.6 | 13.0 / 14.2 → 12.2 / 13.1 | 0.997 → 0.997 | 2.57 → 2.37 | 1,077 → 925 | 1,084 → 562 |
| 390 × 844 touch, 4 | 90.4 → 96.7 | 13.0 / 13.8 → 12.0 / 12.6 | 0.996 → 1.007 | 2.60 → 2.41 | 1,077 → 925 | 1,126 → 590 |

The desktop baseline had variable long frames, especially at the 99th percentile. Simulation pace stayed within 1.2% of baseline in all four comparisons. One trade-off was higher short-term JavaScript heap activity. With one worker, positive heap changes summed over five seconds rose from 234 to 262 MiB on desktop and from 221 to 258 MiB in touch emulation. Median heap drops went from seven to eight. These samples include the extra rendered frames and do not measure retained memory.

## Earlier fixed-step allocation checks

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

## Release AOT measurements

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

## Earlier Release measurements

The table records the earlier performance pass, before the North End expansion, against commit `6f377a0`. The browser comparison used 1280 × 800 headless Chrome on an RTX 4090 at 240 residents, 60 vehicles and 1× speed. Both builds used full visual effects. The previous build used its default four workers. The updated build includes venue visits, signal hardware and lighting, and used one worker with startup tuning disabled.

| Measurement | Before | After |
| --- | ---: | ---: |
| Managed allocations in 1,000 native steps at 300 residents and 80 vehicles | 507 MB | 398 MB |
| Mean simulation and serialization time per update in the browser run | 55.5 ms | 29.4 ms |
| Frames per second with Chrome's frame limit disabled | 66.7 | 61.9 |

The new run advanced 1.002 simulated seconds per real second. Simulation and serialization took less time, while the more detailed scene rendered fewer frames in this uncapped sample. A 390 × 844 touch viewport on the same desktop averaged 30 FPS with Chrome's usual headless frame limit and Auto at tier 1. Physical phone performance will vary. In the full-density worker transport test the first snapshot was 174,032 bytes and the largest of the next 100 ordinary updates was 35,578 bytes.
