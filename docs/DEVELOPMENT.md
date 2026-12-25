# Developing Summer of '46

[Summer of '46](../README.md) · [Explore Maplewood](EXPLORING.md)

| Task | Guide |
| --- | --- |
| Trace a frame or find the method responsible for a calculation | [Simulation logic and source map](SIMULATION.md) |
| Understand resident choices, relationships and memories | [Cognitive society engine](INTELLIGENCE.md) |
| Trace the setup preview and saved towns | [Startup menu](STARTUP-MENU.md) |
| Inspect paths, traffic and decisions in a running town | [Developer lens](EXPLORING.md#developer-lens) |
| Run regression checks or measure a build | [Testing](TESTING.md) |
| Compare earlier builds | [Performance measurements](PERFORMANCE.md) |

## Run locally

Install the **.NET 11 SDK** specified in [`global.json`](../global.json). Run the commands in this guide from the repository root. The project needs no Node.js, npm, separate JavaScript build step or paid dependencies.

```sh
dotnet run --urls http://localhost:5186
```

Open **http://localhost:5186**. The first run restores Microsoft's Blazor WebAssembly packages. The app uses local graphics modules, system fonts, signs and textures.

## Build and publish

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

## Publish to GitHub Pages

In the repository, open **Settings → Pages**, then set **Build and deployment → Source** to **GitHub Actions**. After these files are on `main`, run **Actions → Deploy town to GitHub Pages → Run workflow**, or push to `main`. The deployment job links to [the live town](https://bartczernicki.github.io/IsometricTownSimulation/).

The workflow installs the SDK in `global.json` and its `wasm-tools` workload, publishes Release with AOT and IL stripping, then uploads only the published `wwwroot`. It uses the Pages base path and copies an uncompressed worker runtime alias from that publish's static asset manifest. Local `dotnet run` still serves `/`. Town saves stay in the browser origin where they were created and do not transfer from localhost to Pages.

## Third-party software

Three.js **r180 / 0.180.0** and its required examples modules are vendored under `wwwroot/vendor/three`, unchanged, under the MIT license. See [the preserved license](../wwwroot/vendor/three/LICENSE). Blazor runtime and development server dependencies are Microsoft's .NET packages listed in `IsometricTownSimulation.csproj`.
