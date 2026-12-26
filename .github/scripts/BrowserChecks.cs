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
    throw new ArgumentException("Supply published wwwroot followed by optional fixture names, --setup, --session, --storage, --menu-only, --picker-only or --benchmark.");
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
var journeyChecks = args.Contains("JourneyGraphChecks") || args.Contains("RoutineGraphChecks") || args.Contains("EligibilityBrowserChecks") ||
    args.Contains("EligibilityCapacityChecks") || args.Contains("CoverageChecks") || args.Contains("RoutineDayChecks");
if (args.Contains("RoutineDayChecks"))
    app.MapGet("/fixtures/routine-day.json", () =>
        Results.File(Path.Combine(Repo(), "Tests", "bin", "routine-day.json"), "application/json"));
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

static void Check(bool ok, string message)
{
    if (!ok) throw new InvalidOperationException(message);
}

const string savedRows = "#saved-towns > li.saved-town";
static string Original(int seed) => $"{savedRows}[data-seed='{seed}'][data-slot='']";
static string Copy(int seed) => $"{savedRows}[data-seed='{seed}']:not([data-slot=''])";

async Task CheckStartupLayout()
{
    Check(await page.EvaluateAsync<bool>("""
        () => {
            const root = document.querySelector('.startup');
            const fits = e => e.scrollWidth <= e.clientWidth + 1;
            return fits(root) && [...root.querySelectorAll('button, .saved-town, #saved-towns')].every(fits);
        }
        """), "The startup view or one of its controls overflows horizontally.");
}

/// <summary>Change the save in the running tab while the second tab is still choosing a town.</summary>
async Task CheckStalePicker(IPage picker)
{
    const string revision = """
        async () => (await (await import('./js/town-storage.js')).listTowns(1946))
            .find(town => town.slot === null)?.revision ?? -1
        """;
    var row = picker.Locator(Original(1946));
    var warning = picker.Locator(".startup [role=alert]");
    await picker.Locator("#continue-simulation").ClickAsync();
    await row.Locator(".resume-town:enabled").WaitForAsync();

    async Task CheckConflict(string action)
    {
        var before = await picker.EvaluateAsync<long>(revision);
        await page.EvaluateAsync(save);
        var latest = await picker.EvaluateAsync<long>(revision);
        Check(before > 0 && latest > before, "Could not advance the selected town's revision.");
        await row.Locator(action).ClickAsync();
        await warning.WaitForAsync();
        Check(await picker.Locator("canvas").CountAsync() == 0 && await row.Locator(".resume-town").IsEnabledAsync() &&
            await picker.EvaluateAsync<long>(revision) == latest,
            $"Stale {action} opened a simulation or changed the newer history.");
    }

    await CheckConflict(".resume-town");
    await row.Locator(".delete-town").ClickAsync();
    await row.Locator(".confirm-delete").WaitForAsync();
    await warning.WaitForAsync(new() { State = WaitForSelectorState.Hidden });
    await CheckConflict(".confirm-delete");
    await Launch(picker, Original(1946) + " .resume-town");
    Check(await picker.EvaluateAsync<bool>("maplewood.diagnostics().ownerWorker") != args.Contains("--local"),
        "Unexpected simulation host after retrying the refreshed row.");
    Console.WriteLine("Passed stale resume and delete protection, then resumed the refreshed save.");
}

async Task SetMidnight()
{
    if (await page.Locator("#time").CountAsync() == 0)
        await page.Locator(".icon-button").ClickAsync();
    await page.Locator("#time").WaitForAsync();
    await page.Locator(".clock-presets button").First.ClickAsync();
    await page.WaitForFunctionAsync("""
        () => window.__renderState().snapshot.time === 0 &&
            window.__renderState().snapshot.strays?.length === 4 &&
            document.querySelector('.header-clock')?.textContent.includes('12:00 AM')
        """, null, new() { Timeout = 10000 });
}

/// <summary>Exercises fresh launches and removal using only this browser context's two test saves.</summary>
async Task CheckMenu()
{
    var resume = page.Locator("#continue-simulation");
    var back = page.Locator("#menu-back");
    var saved = page.Locator(savedRows);
    var original = page.Locator(Original(1946));
    var copy = page.Locator(Copy(1946));
    var year = page.Locator("#town-year");
    await page.Locator("#start-default:enabled").WaitForAsync();
    var buttons = page.Locator("#start-default, #continue-simulation, #set-up-town");
    Check((await buttons.AllTextContentsAsync()).ToArray() is
        [var start, var pick, var configure] && start.Contains("Start New Simulation") &&
        pick.Contains("Continue Simulation") && configure.Contains("Configure Simulation") &&
        await resume.IsDisabledAsync(), "Unexpected menu order, labels or empty Continue state.");
    await CheckStartupLayout();
    if (args.Contains("--menu-only")) return;

    await Launch(page);
    await SetMidnight();
    await page.EvaluateAsync(save);
    await page.ReloadAsync();
    await page.Locator("#set-up-town").ClickAsync();
    await year.FillAsync("1947");
    await back.ClickAsync();
    await page.Locator("#continue-simulation:enabled").PressAsync("Enter");
    await original.WaitForAsync();
    Check(await saved.CountAsync() == 1 && await page.EvaluateAsync<bool>(
        "() => !window.maplewood && !document.querySelector('#town-year')"), "Continue must offer a picker even for one save.");
    await back.ClickAsync();
    await page.Locator("#set-up-town").ClickAsync();
    Check(await year.InputValueAsync() == "1947", "Browsing saved towns changed the setup draft.");
    await back.ClickAsync();
    await Launch(page);
    Check(await page.EvaluateAsync<bool>("""
        () => __renderState().world.seed === 1946 && maplewood.diagnostics().people === 240 &&
            __renderState().snapshot.time >= 6 && __renderState().snapshot.time < 7
        """), "Start New Simulation reused the setup draft or the midnight town.");
    await page.EvaluateAsync(save);
    await page.ReloadAsync();
    await resume.ClickAsync();
    await copy.WaitForAsync();
    Check(await saved.CountAsync() == 2 && !string.IsNullOrEmpty(await saved.First.GetAttributeAsync("data-slot")) &&
        await page.EvaluateAsync<bool>("""
            async () => {
                const towns = await (await import('./js/town-storage.js')).listTowns(1946);
                return towns.length === 2 && towns[0].hour >= 6 && towns[1].hour === 0;
            }
            """), "Fresh simulation lost the original or the picker is not newest first.");
    await CheckStartupLayout();
    if (args.Contains("--picker-only")) return;

    async Task Delete(ILocator row)
    {
        await row.Locator(".delete-town").ClickAsync();
        await row.Locator(".confirm-delete").ClickAsync();
        await row.WaitForAsync(new() { State = WaitForSelectorState.Detached });
    }
    await back.ClickAsync();
    await page.Locator("#set-up-town").ClickAsync();
    await year.FillAsync("1947");
    await copy.Locator(".delete-town").ClickAsync();
    await copy.Locator(".confirm-delete").WaitForAsync();
    await CheckStartupLayout();
    Check(await copy.Locator(".cancel-delete:focus").CountAsync() == 1, "Confirmation should focus Cancel.");
    await page.Keyboard.PressAsync("Escape");
    await copy.Locator(".confirm-delete").WaitForAsync(new() { State = WaitForSelectorState.Hidden });
    Check(await copy.Locator(".delete-town:focus").CountAsync() == 1, "Escape did not return focus to Delete.");
    await copy.Locator(".delete-town").ClickAsync();
    await copy.Locator(".cancel-delete").ClickAsync();
    Check(await saved.CountAsync() == 2, "Cancelling deletion removed a town.");
    await Delete(copy);
    Check(await original.IsVisibleAsync() && await year.InputValueAsync() == "1947",
        "Deleting one save affected a sibling or changed the setup draft.");
    await back.ClickAsync();
    await resume.ClickAsync();
    await Delete(original);
    Check(await saved.CountAsync() == 0 && await back.IsVisibleAsync(), "Cannot leave the empty picker.");
    await back.ClickAsync();
    Check(await resume.IsDisabledAsync(), "Continue remained enabled after deleting the last town.");
    await page.ReloadAsync();
    await page.Locator("#start-default:enabled").WaitForAsync();
    Check(await resume.IsDisabledAsync() && await page.EvaluateAsync<bool>("""
        async () => !(await (await import('./js/town-storage.js')).listTowns()).length
        """), "A deleted town returned after reload.");
    Console.WriteLine("Passed fresh starts, saved simulation picker, cancellation and deletion in both views.");
}

/// <summary>Exercises the preview, randomized setup and both saved histories in an isolated browser.</summary>
/// <returns>A task that completes with the original custom town open.</returns>
async Task CheckSetup()
{
    var year = page.Locator("#town-year");
    var people = page.Locator("#setup-people");
    var shape = page.Locator("#setup-shape");
    var counts = page.Locator(".startup .bin b");
    var odds = page.Locator(".startup .odds b");
    await page.Locator("#set-up-town").ClickAsync();
    Check(await year.InputValueAsync() == "1946" && await year.GetAttributeAsync("min") == "1" &&
        await year.GetAttributeAsync("max") == "1000000", "Simulation seed defaults or range changed.");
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
    await year.WaitForAsync();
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
    await page.Locator(Original(seed)).WaitForAsync();
    await people.FillAsync("124");
    await CheckLaunch("#start-town", 124);
    await CheckEligibilityControls("0.8", "0.2");
    await SaveAndReopen();
    await page.Locator(Copy(seed)).WaitForAsync();
    Check(await page.Locator(savedRows).CountAsync() == 2, "Fresh launch replaced an existing town.");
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
    await page.Locator("#menu-back").ClickAsync();
    await page.Locator("#continue-simulation").ClickAsync();
    await CheckLaunch(Copy(seed) + " .resume-town", 124);
    await CheckEligibilityControls("0.8", "0.2");
    await SaveAndReopen();
    await CheckLaunch(Original(seed) + " .resume-town", 123);
    await CheckEligibilityControls("0", "0.5");
    Console.WriteLine("Passed startup previews, random seed replay, independent eligibility settings, separate saves and resume.");
}

/// <summary>Exercise save-and-return and switching between distinct histories sharing the same seed.</summary>
async Task CheckSession()
{
    // Use two free seeds so this can also run with --setup and the default-seed storage checks.
    await page.Locator("#start-default:enabled").WaitForAsync();
    var first = await page.EvaluateAsync<int>("""
        async () => {
            const taken = new Set((await (await import('./js/town-storage.js')).listTowns()).map(t => t.seed));
            let n = 81001;
            while (taken.has(n) || taken.has(n + 1)) n += 2;
            return n;
        }
        """);
    var second = first + 1;
    const string original = "#seed-choice .resume-seed[data-slot='']";
    const string copy = "#seed-choice .resume-seed:not([data-slot=''])";
    var input = page.Locator("#seed");
    var frequency = page.Locator("#eventFrequency");
    var savedAt = page.Locator("#last-saved");
    var exit = page.Locator("#save-return-menu");
    async Task Controls()
    {
        if (await page.Locator(".control-panel.collapsed").CountAsync() > 0)
            await page.Locator(".icon-button").ClickAsync();
        if (await page.Locator(".society-controls:not([open])").CountAsync() > 0)
            await page.Locator(".society-controls > summary").ClickAsync();
        await input.WaitForAsync();
    }
    async Task Active(int seed, string kind)
    {
        await page.WaitForFunctionAsync("""
            seed => !document.querySelector('.scene-loading, #seed-choice[open]') &&
                __renderState().world.seed === seed && !__renderState().suspended
            """, seed);
        await Controls();
        var label = await page.Locator("#active-simulation").InnerTextAsync();
        Check(label.Contains(seed.ToString()) && label.Contains(kind, StringComparison.OrdinalIgnoreCase) &&
            await input.InputValueAsync() == seed.ToString(), $"Wrong active history after switching. Saw {label}.");
    }
    async Task Switch(int seed, string? choice = null)
    {
        await input.FillAsync(seed.ToString());
        await input.PressAsync("Tab");
        if (choice is not null) await page.Locator(choice).ClickAsync();
    }
    async Task CheckPlayback(int hour, double pace, string weather, string events)
    {
        await page.WaitForFunctionAsync("""
            ({ hour, pace, weather, local }) => {
                const state = __renderState(), s = state.snapshot;
                return state.ownerWorker !== local && s.paused && s.time === hour &&
                    s.speed === pace && s.weather === weather;
            }
            """, new { hour, pace, weather, local = args.Contains("--local") }, new() { Timeout = 10000 });
        Check(await frequency.InputValueAsync() == events &&
            await page.Locator(".cycle-button").GetAttributeAsync("aria-pressed") == "false" &&
            await page.Locator(".view-dock button").First.GetAttributeAsync("aria-pressed") == "true" &&
            (await page.Locator(".speed [aria-pressed=true]").InnerTextAsync()).StartsWith(pace.ToString(System.Globalization.CultureInfo.InvariantCulture)) &&
            (await page.Locator(".weather [aria-pressed=true]").TextContentAsync())!.Contains(weather, StringComparison.OrdinalIgnoreCase),
            "Restored controls disagree with the simulation.");
    }
    async Task<long> OriginalRevision() => await page.EvaluateAsync<long>("""
        async seed => (await (await import('./js/town-storage.js')).listTowns(seed)).find(t => !t.slot).revision
        """, first);

    await page.Locator("#set-up-town").ClickAsync();
    await page.Locator("#town-year").FillAsync(first.ToString());
    await Launch(page, "#start-town");
    await Active(first, "Original");
    Check((await savedAt.InnerTextAsync()).Contains("Not saved yet"), "A new simulation reported a prior save.");
    await SetMidnight();
    await page.Locator(".view-dock button").First.ClickAsync();
    await page.Locator(".speed button").Nth(2).ClickAsync();
    await page.Locator(".weather button").Nth(1).ClickAsync();
    await frequency.PressAsync("Home");
    await CheckPlayback(0, 2, "cloudy", "0");
    await page.EvaluateAsync("""
        () => {
            window.restoreTestPut = IDBObjectStore.prototype.put;
            IDBObjectStore.prototype.put = () => { throw new DOMException('Test storage failure', 'QuotaExceededError'); };
        }
        """);
    try
    {
        await exit.ClickAsync();
        await page.Locator(".memory-notice .retry").WaitForAsync();
        await Active(first, "Original");
        Check((await savedAt.InnerTextAsync()).Contains("Not saved yet"), "A failed write updated the save time.");
    }
    finally
    {
        await page.EvaluateAsync("() => { IDBObjectStore.prototype.put = window.restoreTestPut; delete window.restoreTestPut; }");
    }
    await page.Locator(".memory-notice .retry").ClickAsync();
    await savedAt.Filter(new() { HasText = "Last saved" }).WaitForAsync();
    Check((await savedAt.InnerTextAsync()).Any(char.IsDigit), "Successful retry did not show a save timestamp.");
    await exit.ClickAsync();
    await page.Locator("#continue-simulation:enabled").ClickAsync();
    await Launch(page, Original(first) + " .resume-town");
    await Active(first, "Original");
    await CheckPlayback(0, 2, "cloudy", "0");
    Check((await savedAt.InnerTextAsync()).Contains("Last saved"), "Resume lost the last saved time.");
    Check(await page.EvaluateAsync<bool>("""
        () => ['.control-panel', '#active-simulation', '#last-saved', '#save-return-menu'].every(selector => {
            const el = document.querySelector(selector);
            return el.scrollWidth <= el.clientWidth + 1;
        })
        """), "The active simulation or save action overflows its panel.");
    // Check the actual clock mode after unpausing, independently of the control's displayed state.
    var elapsed = await page.EvaluateAsync<double>("maplewood.diagnostics().elapsed");
    await page.Locator(".view-dock button").First.ClickAsync();
    await page.WaitForFunctionAsync("before => maplewood.diagnostics().elapsed > before + 0.2", elapsed);
    await page.Locator(".view-dock button").First.ClickAsync();
    await CheckPlayback(0, 2, "cloudy", "0");

    await Switch(second);
    await Active(second, "Original");
    await CheckPlayback(0, 2, "cloudy", "0");
    var revision = await OriginalRevision();
    await page.Locator(".clock-presets button").Nth(2).ClickAsync();
    await page.Locator(".speed button").First.ClickAsync();
    await page.Locator(".weather button").First.ClickAsync();
    await frequency.PressAsync("End");
    await CheckPlayback(12, .5, "clear", "3");
    await Switch(first, "#cancel-seed");
    await Active(second, "Original");
    await Switch(first);
    await page.Locator("#seed-choice[open]").WaitForAsync();
    await page.Keyboard.PressAsync("Escape");
    await Active(second, "Original");
    Check(await input.EvaluateAsync<bool>("el => el === document.activeElement"), "Escape lost focus on Simulation Seed.");
    Check(await OriginalRevision() == revision, "Cancelling a switch changed the other history.");
    await Switch(first, "#new-seed-simulation");
    await Active(first, "Copy");
    if (!await page.EvaluateAsync<bool>("__renderState().snapshot.paused"))
        await page.Locator(".view-dock button").First.ClickAsync();
    await page.Locator(".clock-presets button").Nth(1).ClickAsync();
    await page.Locator(".speed button").Last.ClickAsync();
    await page.Locator(".weather button").Nth(2).ClickAsync();
    await frequency.PressAsync("Home");
    await CheckPlayback(5, 4, "windy", "0");
    await Switch(second, original);
    await Active(second, "Original");
    await CheckPlayback(12, .5, "clear", "3");
    await Switch(first);
    await page.Locator(copy).WaitForAsync();
    Check(await page.Locator(original).IsVisibleAsync(), "Switching seeds hid the original save.");
    Check(await page.EvaluateAsync<bool>("""
        () => [...document.querySelectorAll('#seed-choice, #seed-choice ul, #seed-choice li, #seed-choice button')]
            .every(el => el.scrollWidth <= el.clientWidth + 1)
        """), "The seed chooser overflows horizontally.");
    Check(await page.EvaluateAsync<bool>("""
        () => document.querySelector('#seed-choice-title').getBoundingClientRect().top >=
            document.querySelector('#seed-choice').getBoundingClientRect().top
        """), "Opening the chooser scrolled the simulation seed out of view.");
    await page.Locator(copy).ClickAsync();
    await Active(first, "Copy");
    await CheckPlayback(5, 4, "windy", "0");
    await frequency.PressAsync("End");
    await page.Locator(".identity").ClickAsync();
    await page.Locator("#start-default:enabled").WaitForAsync();
    Check(await OriginalRevision() == revision && await page.EvaluateAsync<bool>("""
        async seed => {
            const storage = await import('./js/town-storage.js'), towns = await storage.listTowns(seed);
            const copy = towns.find(t => t.slot);
            return towns.length === 2 && copy.hour === 5 &&
                JSON.parse(await storage.loadMemory(seed)).eventFrequency === 0 &&
                JSON.parse(await storage.loadMemory(seed, copy.slot)).eventFrequency === 3;
        }
        """, first), "Returning home lost the final edit or changed the original save.");
    // Simulate an older release's summary, leaving the original WorldMemory bytes intact.
    await page.EvaluateAsync("""
        seed => new Promise((resolve, reject) => {
            const request = indexedDB.open('maplewood-society', 1);
            request.onerror = () => reject(request.error);
            request.onsuccess = () => {
                const db = request.result;
                const transaction = db.transaction('memories', 'readwrite');
                const store = transaction.objectStore('memories'), key = 'summary-' + seed + '-';
                const read = store.get(key);
                read.onsuccess = () => {
                    const summary = read.result;
                    delete summary.playback;
                    store.put(summary, key);
                };
                transaction.onabort = () => reject(transaction.error);
                transaction.oncomplete = () => { db.close(); resolve(); };
            };
        })
        """, first);
    await page.Locator("#continue-simulation").ClickAsync();
    await Launch(page, Original(first) + " .resume-town");
    await Active(first, "Original");
    Check(await frequency.InputValueAsync() == "0" && await page.Locator(".cycle-button").GetAttributeAsync("aria-pressed") == "true" &&
        await page.EvaluateAsync<bool>("""
            () => {
                const s = __renderState().snapshot;
                return !s.paused && s.speed === 1 && s.weather === 'cloudy';
            }
            """), "Legacy resume lost weather or disabled incidents, or failed to default missing controls.");
    await exit.ClickAsync();
    await page.Locator("#start-default:enabled").WaitForAsync();
    Console.WriteLine("Passed save and return, failure recovery, playback restoration, same-seed history selection and legacy resume.");
}

try
{
    await page.GotoAsync(url);
    if (args.Contains("--setup") || args.Contains("--menu-only") || args.Contains("--picker-only")) await CheckMenu();
    if (args.Contains("--menu-only") || args.Contains("--picker-only")) return;
    if (args.Contains("--setup")) await CheckSetup();
    if (args.Contains("--session"))
    {
        if (args.Contains("--setup")) await page.ReloadAsync();
        await CheckSession();
        if (!args.Contains("--storage") && !args.Contains("--benchmark") && args.Skip(1).All(arg => arg.StartsWith("--"))) return;
    }
    // Other fixtures expect a default morning, even when combined with --setup.
    if (!args.Contains("--setup") || args.Contains("--storage") || args.Contains("--benchmark") ||
        args.Skip(1).Any(arg => !arg.StartsWith("--")))
    {
        if (args.Contains("--setup") && !args.Contains("--session")) await page.ReloadAsync();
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
        await page.EvaluateAsync(save);
        var other = await context.NewPageAsync();
        await other.AddInitScriptAsync("localStorage.setItem('maplewood-worker-tuning','off')");
        if (args.Contains("--local"))
            await other.AddInitScriptAsync("window.Worker=class { constructor(){throw new Error('Worker unavailable for test')} }");
        await other.GotoAsync(url);
        await CheckStalePicker(other);
        await SetMidnight();
        await page.EvaluateAsync(save);
        await other.EvaluateAsync(save);
        await other.GetByText("Another tab saved or deleted this town.", new() { Exact = false }).WaitForAsync(new() { Timeout = 5000 });
        if (await other.Locator("#blazor-error-ui").IsVisibleAsync()) throw new InvalidOperationException("Conflict raised a fatal error");
        await other.ReloadAsync();
        await other.Locator("#continue-simulation").ClickAsync();
        await Launch(other, Original(1946) + " .resume-town");
        // A clock preset holds the saved hour even after a reload.
        await other.WaitForFunctionAsync("""
            () => window.__renderState().snapshot.time === 0 &&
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
