#:sdk Microsoft.NET.Sdk.Web
#:package Microsoft.Playwright@1.56.0
#:property PublishAot=false

// Run from the repository root against the published wwwroot. Test hooks are
// added to the in-memory response only. No test assets are published.
using System.Text.Json;
using Microsoft.Playwright;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

if (args.Length == 0)
    throw new ArgumentException("Supply published wwwroot followed by optional fixture names, --setup or --benchmark.");
static string Repo([System.Runtime.CompilerServices.CallerFilePath] string script = "") =>
    Path.GetFullPath(Path.Combine(Path.GetDirectoryName(script)!, "..", ".."));
var root = Path.GetFullPath(args[0], Repo());
var index = File.ReadAllText(Path.Combine(root, "index.html"));
var prefix = System.Text.RegularExpressions.Regex.Match(index, "<base href=\"([^\"]+)\"").Groups[1].Value;
if (!prefix.StartsWith('/') || !prefix.EndsWith('/')) throw new InvalidDataException("Missing base path");
var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { WebRootPath = root });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
var app = builder.Build();
if (prefix != "/") app.UsePathBase(prefix.TrimEnd('/'));
var journeyChecks = args.Contains("JourneyGraphChecks") || args.Contains("EligibilityBrowserChecks") ||
    args.Contains("EligibilityCapacityChecks");
if (args.Contains("EligibilityCapacityChecks"))
    app.MapGet("/fixtures/eligibility-capacity.json", () =>
        Results.File(Path.Combine(Repo(), "Tests", "bin", "eligibility-capacity.json"), "application/json"));
if (journeyChecks)
{
    foreach (var name in new[] { "MaryHarris", "ArthurClark" })
        app.MapGet($"/fixtures/{name}.json", () => Results.File(Path.Combine(Repo(), "Tests", "Fixtures", name + ".json"), "application/json"));
}
app.MapGet("/js/town.js", () => Results.Text(File.ReadAllText(Path.Combine(root, "js", "town.js")) +
    "\nwindow.__renderState = () => town; window.__lights = () => town.lampLights;" +
    (journeyChecks ? "\nwindow.__journeyOwner = () => [...lifeOwners][0];" : ""), "text/javascript"));
app.UseRouting();
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions { ServeUnknownFileTypes = true });
await app.StartAsync();
var url = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single() + prefix;
using var playwright = await Playwright.CreateAsync();
await using var browser = await playwright.Chromium.LaunchAsync(new() {
    Channel = Environment.GetEnvironmentVariable("TOWN_BROWSER") ?? "chrome",
    Headless = true, Args = args.Contains("--uncapped")
        ? ["--enable-unsafe-swiftshader", "--disable-frame-rate-limit", "--disable-gpu-vsync", "--enable-precise-memory-info"]
        : ["--enable-unsafe-swiftshader"]
});
var mobile = args.Contains("--compact") || args.Contains("--mobile") || args.Contains("--landscape") || args.Contains("--tablet");
await using var context = await browser.NewContextAsync(new() {
    ViewportSize = args.Contains("--landscape") ? new() { Width = 844, Height = 390 } :
        args.Contains("--tablet") ? new() { Width = 820, Height = 1180 } :
        args.Contains("--compact") ? new() { Width = 320, Height = 568 } :
        mobile ? new() { Width = 390, Height = 844 } : new() { Width = 1280, Height = 800 },
    HasTouch = mobile, IsMobile = mobile, ReducedMotion = mobile ? ReducedMotion.Reduce : ReducedMotion.NoPreference
});
var page = await context.NewPageAsync();
if (journeyChecks)
{
    // Send trusted browser input, including the native focus traversal that
    // dispatchEvent(new KeyboardEvent(...)) cannot exercise.
    await page.ExposeFunctionAsync("__journeyKey", (string key) => page.Keyboard.PressAsync(key));
    await page.ExposeFunctionAsync("__journeyHover", (string selector) =>
        page.Locator(selector).HoverAsync(new() { Timeout = 5000 }));
    if (mobile) await page.ExposeFunctionAsync("__journeyTap", (string selector) =>
        page.Locator(selector).TapAsync(new() { Timeout = 5000 }));
}
page.PageError += (_, message) => Console.Error.WriteLine(message);
page.Response += (_, response) => { if (response.Status >= 400) Console.Error.WriteLine($"{response.Status} {response.Url}"); };
page.Console += (_, msg) => { if (msg.Type == "error") Console.Error.WriteLine(msg.Text); };
if (!args.Contains("--gpu"))
    await page.AddInitScriptAsync("Object.defineProperty(navigator,'gpu',{value:undefined})");
if (!args.Contains("--tune"))
    await page.AddInitScriptAsync("localStorage.setItem('maplewood-worker-tuning','off')");
if (args.Contains("--one-worker"))
    await page.AddInitScriptAsync("window.__oneWorker = true");
if (args.Contains("--local"))
    await page.AddInitScriptAsync("window.Worker=class { constructor(){throw new Error('Worker unavailable for test')} }");
const string save = "() => window.__renderState().dotnet.invokeMethodAsync('SaveNow')";

/// <summary>Starts a town from the menu and waits until its first frame is available.</summary>
/// <param name="tab">Browser page showing the opening menu or setup.</param>
/// <param name="button">Selector for the quick, fresh or saved launch action.</param>
/// <returns>A task completing after startup, including any history restore.</returns>
static async Task Launch(IPage tab, string button = "#start-default")
{
    await tab.Locator(button).ClickAsync();
    await tab.WaitForFunctionAsync("() => window.maplewood?.diagnostics().ready || document.querySelector('.scene-error')", null, new() { Timeout = 30000 });
    if (await tab.Locator(".scene-error").CountAsync() != 0)
        throw new InvalidOperationException(await tab.Locator(".scene-error").InnerTextAsync());
    await tab.Locator(".scene-loading").WaitForAsync(new() { State = WaitForSelectorState.Hidden });
}

/// <summary>Exercises the preview, randomized setup and both saved histories in an isolated browser.</summary>
/// <returns>A task that completes with the original custom town open.</returns>
async Task CheckSetup()
{
    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
    var year = page.Locator("#town-year");
    var people = page.Locator("#setup-people");
    var shape = page.Locator("#setup-shape");
    var counts = page.Locator(".startup .bin b");
    var odds = page.Locator(".startup .odds b");
    await page.Locator("#set-up-town").ClickAsync();
    Check(await year.InputValueAsync() == "1946" && await year.GetAttributeAsync("min") == "1" &&
        await year.GetAttributeAsync("max") == "1000000", "Town year defaults or range changed.");
    await page.Locator("#setup-trait").SelectOptionAsync("Extraversion");
    await shape.SelectOptionAsync("Uniform");
    Check((await counts.AllTextContentsAsync()).SequenceEqual(["49", "42", "52", "55", "42"]) &&
        await odds.Nth(2).TextContentAsync() == "40.1%", "Incorrect default preview.");
    await shape.SelectOptionAsync("MostlyHigh");
    Check((await counts.AllTextContentsAsync()).SequenceEqual(["25", "32", "29", "46", "108"]) &&
        await odds.Nth(2).TextContentAsync() == "50.2%", "Extraversion did not update both charts.");
    await year.FillAsync("1000001");
    Check(await page.Locator("#start-town").IsDisabledAsync(), "Invalid seed allowed launch.");
    await year.FillAsync("1946");
    await people.FillAsync("0");
    Check((await counts.AllTextContentsAsync()).All(count => count == "0") &&
        (await odds.AllTextContentsAsync()).All(chance => chance == "—"), "Empty town reported activity odds.");
    await people.FillAsync("123");
    await page.Locator("#setup-traffic").FillAsync("0");
    await page.Locator("#setup-social").PressAsync("End");
    await page.Locator("#setup-random").PressAsync("End");
    var roll = page.Locator("#roll-seed");
    await roll.ClickAsync();
    var seed = int.Parse(await year.InputValueAsync());
    var sample = await counts.AllTextContentsAsync();
    var chances = await odds.AllTextContentsAsync();
    Check(seed is >= 1 and <= 1000000 and not 1946 && sample.Sum(int.Parse) == 123 &&
        await shape.InputValueAsync() == "MostlyHigh", "Random changed the profile or returned an invalid seed.");
    await roll.ClickAsync();
    Check(int.Parse(await year.InputValueAsync()) != seed, "Consecutive rolls repeated the same seed.");
    await year.FillAsync(seed.ToString());
    await page.Locator("#menu-back").ClickAsync();
    await page.Locator("#set-up-town").ClickAsync();
    Check((await counts.AllTextContentsAsync()).SequenceEqual(sample) && (await odds.AllTextContentsAsync()).SequenceEqual(chances),
        "Manual seed replay or returning to setup lost the draft.");
    Check(page.Workers.Count == 0 && await page.EvaluateAsync<bool>("""
        async () => !window.maplewood && !(await (await import('./js/town-storage.js')).listTowns()).length
        """), "Preview started the simulation or wrote a town.");

    async Task CheckLaunch(string button, int population)
    {
        await Launch(page, button);
        Check(await page.EvaluateAsync<bool>("""
            ({seed, population, local}) => {
                const d = maplewood.diagnostics();
                return __renderState().world.seed === seed && d.people === population &&
                    d.ownerWorker !== local && !d.errors.length && (population !== 123 || d.vehicles === 0);
            }
            """, new { seed, population, local = args.Contains("--local") }), "Wrong town, density or execution mode.");
    }
    async Task SaveAndReopen()
    {
        await page.EvaluateAsync(save);
        await page.ReloadAsync();
        await page.Locator("#set-up-town").ClickAsync();
    }
    async Task CheckEligibilityControls(string recall, string variation)
    {
        if (await page.Locator(".control-panel.collapsed").CountAsync() > 0)
            await page.Locator(".icon-button").ClickAsync();
        await page.Locator(".society-controls > summary").ClickAsync();
        Check(await page.Locator("#baseRecall").InputValueAsync() == recall &&
            await page.Locator("#travelVariation").InputValueAsync() == variation,
            "Town controls lost recall probability or travel-time variation.");
    }
    await CheckLaunch("#start-town", 123);
    await CheckEligibilityControls("0.8", "0.2");
    await page.Locator("#baseRecall").PressAsync("Home");
    await page.Locator("#travelVariation").PressAsync("End");
    await SaveAndReopen();
    await year.FillAsync(seed.ToString());
    await page.Locator("#continue-town").WaitForAsync();
    await people.FillAsync("124");
    await CheckLaunch("#start-town", 124);
    await CheckEligibilityControls("0.8", "0.2");
    await SaveAndReopen();
    var saved = page.Locator("#saved-town");
    await saved.WaitForAsync();
    Check(await saved.Locator("option:enabled").CountAsync() == 2, "Fresh launch replaced an existing town.");
    Check(await page.EvaluateAsync<bool>("""
        async seed => {
            const { listTowns, loadMemory } = await import('./js/town-storage.js');
            const towns = await listTowns(seed);
            const original = JSON.parse(towns.find(t => t.slot === null).optionsJson);
            const memory = JSON.parse(await loadMemory(seed));
            return towns.length === 2 && original.profile.extraversion === 3 &&
                original.sociability === 2 && original.randomness === 1 &&
                [original, memory].every(town => town.baseRecall === 0 && town.travelVariation === .5);
        }
        """, seed), "Saved town lost the custom profile or decision settings.");
    var copy = await saved.EvaluateAsync<string>("(el, seed) => [...el.options].find(o => o.value && o.value !== seed).value", seed.ToString());
    await saved.SelectOptionAsync(copy);
    await CheckLaunch("#continue-town", 124);
    await CheckEligibilityControls("0.8", "0.2");
    await SaveAndReopen();
    await saved.SelectOptionAsync(seed.ToString());
    await CheckLaunch("#continue-town", 123);
    await CheckEligibilityControls("0", "0.5");
    Console.WriteLine("Passed startup previews, random seed replay, independent eligibility settings, separate saves and resume.");
}

try
{
    await page.GotoAsync(url);
    if (args.Contains("--setup")) await CheckSetup();
    // Other fixtures expect a default morning, even when combined with --setup.
    if (!args.Contains("--setup") || args.Contains("--storage") || args.Contains("--benchmark") ||
        args.Skip(1).Any(arg => !arg.StartsWith("--")))
    {
        if (args.Contains("--setup")) await page.ReloadAsync();
        await Launch(page);
    }
    Console.WriteLine("Ready after " + await page.EvaluateAsync<int>("Math.round(performance.now())") + " ms");
    if (journeyChecks && await page.EvaluateAsync<bool>("window.__renderState().ownerWorker") == args.Contains("--local"))
        throw new InvalidOperationException("Journey checks started in the wrong execution mode.");
    if (args.Contains("--benchmark"))
    {
        Console.WriteLine(await page.EvaluateAsync<JsonElement>("""
            async () => {
                const wait = ms => new Promise(r => setTimeout(r, ms));
                await wait(3000);
                // Worker counters include startup. Compare only the timed window and
                // normalize by simulation steps, since a frame can advance several.
                const before = await maplewood.lifeMetrics();
                const a = maplewood.diagnostics(), start = performance.now();
                const gaps = [];
                let previous, frame;
                const record = timestamp => {
                    if (previous !== undefined) gaps.push(timestamp - previous);
                    previous = timestamp;
                    frame = requestAnimationFrame(record);
                };
                frame = requestAnimationFrame(record);
                await wait(10000);
                cancelAnimationFrame(frame);
                const b = maplewood.diagnostics(), duration = (performance.now()-start)/1000;
                const metrics = await maplewood.lifeMetrics();
                const steps = Math.round((metrics?.elapsed - before?.elapsed) * 20);
                const comparable = steps > 0 && metrics.activeWorkers === before.activeWorkers &&
                    metrics.workloadRevision === before.workloadRevision && metrics.speed === before.speed;
                const perStep = key => (metrics[key] - before[key]) / steps;
                gaps.sort((x,y) => x-y);
                const gl = document.querySelector('canvas').getContext('webgl2');
                return { gpu: gl.getParameter(gl.getExtension('WEBGL_debug_renderer_info')?.UNMASKED_RENDERER_WEBGL || gl.RENDERER),
                    quality: maplewood.renderQuality(), fps: (b.frames-a.frames)/duration,
                    p95FrameGapMs: gaps[Math.ceil(gaps.length * .95) - 1] ?? null,
                    p99FrameGapMs: gaps[Math.ceil(gaps.length * .99) - 1] ?? null,
                    msPerStep: comparable ? { simulation: perStep('simulationMilliseconds'),
                        serialize: perStep('serializationMilliseconds') } : null,
                    pace: (b.elapsed-a.elapsed)/duration, calls:b.drawCalls, metrics };
            }
            """));
    }
    var fixtures = args.Skip(1).Where(name => !name.StartsWith("--")).ToArray();
    foreach (var name in fixtures)
    {
        var source = File.ReadAllText(Path.Combine(Repo(), "Tests", name + ".js")).Replace("'/js/", "'" + url + "js/");
        if (await page.Locator(".control-panel.collapsed").CountAsync() > 0 && name != "ExperienceChecks")
            await page.Locator(".icon-button").ClickAsync();
        // Keep a real pointerleave from cancelling the synthetic hover over the school.
        if (name == "InteriorChecks") await page.Mouse.MoveAsync(-10, -10);
        var result = await page.EvaluateAsync<JsonElement>("""
            async source => {
                const url = URL.createObjectURL(new Blob([source], {type:'text/javascript'}));
                try {
                    const mod = await import(url), results = {};
                    for(const [name,fn] of Object.entries(mod)) if(name.startsWith('run')) results[name] = await fn();
                    return results;
                } finally { URL.revokeObjectURL(url); }
            }
            """, source);
        Console.WriteLine(name + " " + result);
    }
    if (args.Contains("--storage"))
    {
        // A second page has its own loaded revision but shares this profile's IndexedDB.
        var other = await context.NewPageAsync();
        await other.AddInitScriptAsync("localStorage.setItem('maplewood-worker-tuning','off')");
        if (args.Contains("--local"))
            await other.AddInitScriptAsync("window.Worker=class { constructor(){throw new Error('Worker unavailable for test')} }");
        await other.GotoAsync(url);
        await Launch(other);
        if (await page.Locator("#time").CountAsync() == 0)
            await page.Locator(".icon-button").ClickAsync();
        await page.Locator("#time").WaitForAsync();
        await page.Locator(".clock-presets button").First.ClickAsync();
        const string midnight = """
            () => window.__renderState().snapshot.time === 0 &&
                window.__renderState().snapshot.strays?.length === 4 &&
                document.querySelector('.header-clock')?.textContent.includes('12:00 AM')
            """;
        await page.WaitForFunctionAsync(midnight, null, new() { Timeout = 10000 });
        await page.EvaluateAsync(save);
        await other.EvaluateAsync(save);
        await other.GetByText("Another tab saved this town.", new() { Exact = false }).WaitForAsync(new() { Timeout = 5000 });
        if (await other.Locator("#blazor-error-ui").IsVisibleAsync()) throw new InvalidOperationException("Conflict raised a fatal error");
        await other.ReloadAsync();
        await Launch(other);
        // The saved hour is restored, then the default moving clock resumes.
        await other.WaitForFunctionAsync("""
            () => window.__renderState().snapshot.time < .25 &&
                window.__renderState().snapshot.strays?.length === 4 &&
                document.querySelector('.header-clock')?.textContent.includes('12:')
            """, null, new() { Timeout = 10000 });
        if (args.Contains("--local"))
        {
            var fallback = other.Locator(".memory-notice").Filter(new() { HasText = "running in the main window" });
            await fallback.GetByRole(AriaRole.Button, new() { Name = "Dismiss memory notice" }).ClickAsync(new() { Timeout = 5000 });
            await fallback.WaitForAsync(new() { State = WaitForSelectorState.Hidden });
        }
        await other.EvaluateAsync(save);
        if (await other.Locator(".memory-notice").IsVisibleAsync()) throw new InvalidOperationException("Reload did not restore saving");
        await other.CloseAsync();
        Console.WriteLine("Passed concurrent-tab save protection and midnight reload.");
    }
    if (await page.EvaluateAsync<bool>("maplewood.diagnostics().errors.length > 0") ||
        await page.Locator("#blazor-error-ui").IsVisibleAsync())
        throw new InvalidOperationException("Runtime error in town");
}
catch
{
    Console.Error.WriteLine(await page.Locator("body").InnerTextAsync());
    throw;
}
finally
{
    if (Environment.GetEnvironmentVariable("TOWN_SCREENSHOT") is string capture)
        await page.ScreenshotAsync(new() { Path = capture });
    await app.StopAsync();
}
