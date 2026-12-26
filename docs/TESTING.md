# Testing Maplewood

[Summer of '46](../README.md) · [Developer guide](DEVELOPMENT.md) · [Performance measurements](PERFORMANCE.md)

Run these commands from the repository root. See [build and publish](DEVELOPMENT.md#build-and-publish) for the .NET SDK and WebAssembly tools.

[Native checks](#native-net) · [Browser checks](#browser) · [Benchmarks](#benchmarks)

## Native .NET

Run a focused suite from the repository root. Replace `--intelligence` with another option below, or omit the final `-- --intelligence` for the combined regression suite.

```sh
dotnet run --project Tests/TownChecks.csproj -c Release -- --intelligence
```

| Option | What it checks |
| --- | --- |
| `--setup` | Seed replay, distribution shapes, preview probabilities, first-frame equivalence and saved profile restoration |
| `--eligibility` | Recall and travel distributions, filtering, waits, retries, travel costs and read-only evidence |
| `--intelligence` | Decisions, conversations, event sharing and retention, stories, inactive residents, persistence, train phases and fountain timing |
| `--decision-lifecycle` | Decision types, continuing commitments, linked conversations, interruptions and restored history |
| `--routines 5` | Daily repeat protection, attendance, protected duties, outcomes, genuine multi-option decisions and coverage at 6, 12 and 24 hours in seeds 1946–1950 |
| `--clock-seek` | Moving and held clocks, repeated forward and backward drags, local and visiting traffic, commutes and consistent ownership |
| `--decision-journey` | [Mary and Arthur’s recorded histories](../Tests/Fixtures/), replacement links, probability totals and deterministic replay with and without inspection |
| `--commitments` | Priorities, final approach protection and conditions that can interrupt a plan |
| `--cargo` | Fallen cargo frequency, tool availability, response timing, backup volunteers, forecasts and saved calls |
| `--forecast` | Estimates after eating, scheduled hours, train timing, compact and expanded reports, and unchanged random draws |
| `--decision-days` | One day per seed from 1946 through 1950, reporting outcomes by priority and activity. Append a seed to run just that day. |
| `--decision-capacity` | Save and reload 9,600 decisions with 57,600 individual utility breakdowns and 330,000 Step 1 results under the existing size limit |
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

## Browser

The headless harness uses the .NET Playwright package and installed Chrome by default. Set `TOWN_BROWSER` to another installed Chromium channel such as `msedge` if needed. From the repository root, publish and prepare a fresh static build before testing it.

```sh
dotnet publish IsometricTownSimulation.csproj -c Release -o bin/town-publish
dotnet run --file .github/scripts/PreparePages.cs -- "$PWD/bin/town-publish" /
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot --setup
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot --setup --mobile --local
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot --session
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot --session --local
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot --storage TownStorageChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot ExperienceChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot OccupantChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot --compact --local OccupantChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot JourneyGraphChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot CoverageChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot --compact --local CoverageChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot ClockSeekChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot --local ClockSeekChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot RoutineGraphChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot --compact --local RoutineGraphChecks
dotnet run --project Tests/TownChecks.csproj -c Release -- --routines 5 --memory-output Tests/bin/routine-day.json
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot RoutineDayChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot --compact RoutineDayChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot EligibilityBrowserChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot --compact EligibilityBrowserChecks
dotnet run --project Tests/TownChecks.csproj -c Release -- --decision-capacity --memory-output Tests/bin/eligibility-capacity.json
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot EligibilityCapacityChecks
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
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot --uncapped --benchmark --one-worker PerformanceChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot --uncapped --one-worker DayPaceChecks
dotnet run --file .github/scripts/BrowserChecks.cs -- bin/town-publish/wwwroot --benchmark --gpu --tune
```

Pass fixture names from `Tests/` without the `.js` extension. The harness opens a fresh browser context for each invocation, which keeps the `ExperienceChecks` save and seed tests separate from your town. With no fixture name it checks startup. Desktop is the default. The touch viewports are 320 × 568 for `--compact`, 390 × 844 for `--mobile`, 844 × 390 for `--landscape` and 820 × 1180 for `--tablet`. Use `--local` to exercise the main-thread fallback or `--storage` to check save conflicts and recovery in two tabs.

### Startup and saved towns

`--setup` starts two simulations with seed 1946, checks that their histories stay separate and exercises Resume, Cancel, Escape and confirmed deletion. It also checks that Continue is disabled after the last town is removed and that the configuration draft survives a trip back to the menu.

`--session` checks saving and returning to the menu, recovery after a failed save, restored controls and the choice between resuming and starting fresh when a seed has previous saves. Run it again with `--local` to cover the main-thread host.

`--storage TownStorageChecks` covers stale Resume and Delete actions, concurrent saves, legacy data, transaction rollback and reuse of a deleted seed. For screenshots, set `TOWN_SCREENSHOT` to a PNG path and use `--menu-only` for the empty menu or `--picker-only` for the chooser with two saved towns.

### Morning and overnight scenarios

`ClockSeekChecks` moves the clock between 5 AM and noon with playback running, paused and held. It compares rendered vehicles with saved ownership, passengers and positions, then repeats with traffic disabled and restored.

`CoverageChecks` checks the counts, filtering and navigation to a resident’s story. `RoutineGraphChecks` inspects live options and their recorded probabilities. `RoutineDayChecks` uses the seed 1946 save generated by the preceding native command. It inspects all 240 histories and exercises the detailed calculations for each routine type after reload.

`MorningChecks` follows a fresh town from 6 to 10 AM. It checks both morning deliveries and how many households are waking up, counts moving commuters, verifies that cyclists are visible on their bicycles and compares the clock to elapsed simulation time.

`MovingNightChecks` runs from 11:36 PM to the first edition using the visible clock controls. It checks that midnight preserves the piano performance, last call has its own live event, four animals arrive, children are inside by 3 AM and the newspaper presses start. `ScheduleChecks` covers the held 2 AM shortcut and its exterior Visit with both the worker and the local fallback.

## Benchmarks

`FrameCosts` measures five seconds of ordinary rendering after a 2.5-second warmup with one and four workers. Use `--one-worker` to isolate the renderer. The fixture records actual WebGL array-buffer updates, animation and batching time, and the 95th and 99th percentile frame gaps. Heap growth sums positive changes in Chrome's main-page heap samples. Drops can indicate garbage collection. Neither figure measures total JavaScript allocations or worker memory.

`--benchmark` measures rendering, frame gaps and simulation pace after warmup. It reports simulation and serialization time per step when worker metrics are available for the same workload. `--gpu` permits WebGPU, and `--tune` enables automatic worker selection. Leave both off for repeatable comparisons with `PerformanceChecks`, which varies density, speed and worker count.

The focused `--benchmark --one-worker PerformanceChecks` run starts with the default 1× workload. It then measures 300 residents and 80 cars at 4× with the story closed and again with a sampled decision open. Compare medians of alternating runs on the same machine. Reported JavaScript heap size excludes GPU and worker memory.

`DayPaceChecks` follows a full 24 hours at 4× in the browser with 300 residents, 80 vehicles and the usual incidents and saves. Allow about six minutes. It reports the overall speed, step costs, frame gaps and JavaScript heap at four-hour intervals and checks that traffic and the clock keep running.

To repeat the AOT comparison, publish twice with separate `--artifacts-path` and `-o` directories. Pass `-p:RunAOTCompilation=false` only for the interpreted version. Prepare both with `PreparePages.cs` and the same base path. Run `--uncapped --benchmark` three times per version, then run `--uncapped --mobile --benchmark` and `--uncapped PerformanceChecks` once each. The `--uncapped` flag asks Chrome to disable the frame rate limit and vertical sync.
