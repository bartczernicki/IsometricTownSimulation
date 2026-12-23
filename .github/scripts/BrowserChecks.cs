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
    throw new ArgumentException("Supply published wwwroot followed by optional fixture names or --benchmark.");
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
var journeyChecks = args.Contains("JourneyGraphChecks");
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
try
{
    await page.GotoAsync(url);
    await page.WaitForFunctionAsync("() => window.maplewood?.diagnostics().ready || document.querySelector('.scene-error')", null, new() { Timeout = 30000 });
    if (await page.Locator(".scene-error").CountAsync() != 0)
        throw new InvalidOperationException(await page.Locator(".scene-error").InnerTextAsync());
    await page.Locator(".scene-loading").WaitForAsync(new() { State = WaitForSelectorState.Hidden });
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
        await other.WaitForFunctionAsync("() => window.maplewood?.diagnostics().ready && !document.querySelector('.scene-loading')");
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
        const string save = "() => window.__renderState().dotnet.invokeMethodAsync('SaveNow')";
        await page.EvaluateAsync(save);
        await other.EvaluateAsync(save);
        await other.GetByText("Another tab saved this town.", new() { Exact = false }).WaitForAsync(new() { Timeout = 5000 });
        if (await other.Locator("#blazor-error-ui").IsVisibleAsync()) throw new InvalidOperationException("Conflict raised a fatal error");
        await other.ReloadAsync();
        await other.WaitForFunctionAsync("() => window.maplewood?.diagnostics().ready && !document.querySelector('.scene-loading')");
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
