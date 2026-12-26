using System.Globalization;
using IsometricTownSimulation.Components.Decisions.Journey;
using IsometricTownSimulation.Components.Events;
using IsometricTownSimulation.Components.Startup;
using IsometricTownSimulation.Components.Stories;
using IsometricTownSimulation.Events;
using IsometricTownSimulation.Events.Scheduled;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Snapshots;
using IsometricTownSimulation.Workers;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace IsometricTownSimulation;

/// <summary>Starts the town and coordinates controls, selections, saved memories and renderer updates.</summary>
public partial class App : IAsyncDisposable
{
    // -----------------------------------------------------------------------------
    // Application state
    // -----------------------------------------------------------------------------

    private IJSObjectReference? module;
    private IJSObjectReference? helpModule, helpController;
    private ElementReference controlPanel;
    private DotNetObjectReference<App>? reference;
    private LifeHost? simulation;
    private TownStats stats = new();

    private TownStart.Launch? launch;
    private bool starting, ready, switchingSeed;
    private string loadingStage = "Starting the town engine…";
    private int loadingStep = 1;
    private int seed = 1946;
    private int seedControlVersion;
    private int simulationGeneration;
    private DistributionProfile profile;
    private string? error;
    private string? notice;

    private readonly Dictionary<string, object> pendingSettings = new();
    private Task? settingsTask;
    private readonly SemaphoreSlim saveLock = new(1, 1);
    private bool memoryWritable = true;
    private double lastSave;
    private DateTime retryAfter;

    private bool panelOpen = true, panelToggled, narrow, eventsOpen;
    private string? decisionSetting, focusedDecisionSetting;
    private bool ConfiguringDecision => decisionSetting is not null;
    private bool ControlsVisible => panelOpen || ConfiguringDecision;
    private SocietyIncident[] incidents = [];
    private MomentVisit? moment;
    private bool visiting, startingFire;

    private bool dayCycle = TownSimulation.StartDayCycle;
    private double time = TownSimulation.StartHour, speed = 1;
    private bool paused, draggingClock;
    private int clockRevision;
    private string weather = TownSimulation.StartWeather;
    private int traffic = 60, people = 240;
    private double randomness = IntelligenceWorld.DefaultRandomness, sociability = 1, eventFrequency = 1;
    private double baseRecall = IntelligenceWorld.DefaultBaseRecall, travelVariation = IntelligenceWorld.DefaultTravelVariation;

    private string debugMode = "none";
    private string quality = "auto";
    private string bubbles = "events";
    private int workerCount = 1;
    private bool changingWorkers;
    private string computeStatus = "Checking GPU compute…";

    private bool cinematic, following, exploring, placeNames;
    private TownStory? selected;
    private InspectorReport? inspector;
    private ChoiceSnapshot? snapshot;
    private bool inspectorOpen, refreshing;

    private static string Aria(bool value) => value ? "true" : "false";
    private static string Number(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    // -----------------------------------------------------------------------------
    // Startup and initialization
    // -----------------------------------------------------------------------------

    /// <summary>Keep the chooser and its draft until the selected history has actually been restored.</summary>
    /// <param name="choice">Validated generation settings and the history to open or create.</param>
    /// <returns>False if the chooser should refresh and stay open.</returns>
    private async Task<bool> StartTown(TownStart.Launch choice)
    {
        if (launch is not null) return false;
        if (choice.Revision is long revision)
        {
            try
            {
                module ??= await JS.InvokeAsync<IJSObjectReference>("import", "./js/town.js");
                var candidate = await CreateHost(module, choice.Options);
                if (!await RestoreMemories(candidate, choice.Options.Seed, choice.Slot, revision))
                {
                    await candidate.DisposeAsync();
                    notice = null;
                    return false;
                }
                simulation = candidate;
            }
            catch (JSException ex)
            {
                Console.WriteLine(ex);
                return false;
            }
        }
        launch = choice;
        (seed, people, traffic, sociability, randomness, profile, baseRecall, travelVariation) = choice.Options;
        StateHasChanged();
        return true;
    }

    private async Task<LifeHost> CreateHost(IJSObjectReference renderer, TownSetupOptions options)
    {
        try { return await LifeHost.CreateWorkerAsync(renderer, options); }
        catch (JSException ex)
        {
            notice = "Background processing is unavailable. Maplewood is running in the main window.";
            Console.WriteLine(ex);
            return LifeHost.Local(options);
        }
    }

    [JSInvokable] public void Loading(string stage, int step)
    {
        loadingStage = stage;
        loadingStep = step;
        StateHasChanged();
    }

    /// <summary>Starts the town and moves focus when switching between decisions and town controls.</summary>
    /// <param name="firstRender">True for the opening menu, which does not need the simulation host.</param>
    /// <returns>A task that completes after any pending focus change or startup work.</returns>
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (focusedDecisionSetting != decisionSetting && helpController is not null)
        {
            focusedDecisionSetting = decisionSetting;
            try
            {
                if (decisionSetting is null) await helpController.InvokeVoidAsync("returnToDecision");
                else await helpController.InvokeVoidAsync("focusDecisionSetting", decisionSetting);
            }
            catch (JSException ex) { notice = ex.Message; }
        }
        if (launch is null || starting) return;
        starting = true;
        try
        {
            helpModule = await JS.InvokeAsync<IJSObjectReference>("import", "./js/control-help.js");
            helpController = await helpModule.InvokeAsync<IJSObjectReference>("initialize", controlPanel);
            module ??= await JS.InvokeAsync<IJSObjectReference>("import", "./js/town.js");
            quality = await module.InvokeAsync<string>("loadQuality");
            bubbles = await module.InvokeAsync<string>("loadBubbles");
            simulation ??= await CreateHost(module, launch.Options);
            Loading("Preparing the town…", 2);
            reference = DotNetObjectReference.Create(this);
            stats = await module.InvokeAsync<TownStats>("initialize", "town-canvas", reference, simulation.Worker, quality, null, seed);
            lastSave = stats.Elapsed;
            time = stats.Time;
            ready = true;
            StateHasChanged();
            if (simulation.IsWorker)
            {
                changingWorkers = true;
                StateHasChanged();
                try { workerCount = await module.InvokeAsync<int>("chooseWorkers", simulation.Worker); }
                catch (JSException ex) { WorkerFailure($"Using one life worker. {ex.Message}"); }
                finally { changingWorkers = false; StateHasChanged(); }
            }
        }
        catch (JSException ex) { error = ex.Message; StateHasChanged(); }
    }

    // -----------------------------------------------------------------------------
    // Settings management
    // -----------------------------------------------------------------------------

    /// <summary>
    /// Keeps the latest pending value for each control and shares one task across a burst of slider changes.
    /// </summary>
    /// <param name="key">Town control to update.</param>
    /// <param name="value">New value replacing any queued value for this control.</param>
    /// <returns>The task processing the pending settings.</returns>
    private Task QueueSetting(string key, object value)
    {
        pendingSettings[key] = value;
        return settingsTask ??= FlushSettings();
    }

    /// <summary>
    /// Applies pending controls in batches and includes the clock revision when a batch changes the time.
    /// </summary>
    /// <returns>A task that completes when the queue drains or the simulation becomes unavailable or reports an error.</returns>
    private async Task FlushSettings()
    {
        try
        {
            while (pendingSettings.Count > 0)
            {
                await Task.Delay(85);
                if (simulation is null || module is null) break;
                var settings = pendingSettings.ToArray();
                var requestedClock = pendingSettings.ContainsKey("time") || pendingSettings.ContainsKey(TownSimulation.BarClosing)
                    ? clockRevision : 0;
                pendingSettings.Clear();
                foreach (var entry in settings) await simulation.Configure(entry.Key, entry.Value);
                await module.InvokeVoidAsync("settingsChanged", requestedClock);
            }
        }
        catch (JSException ex) { error = ex.Message; }
        finally { settingsTask = null; }
    }

    private async Task Apply(string key, object value)
    {
        if (simulation is null || module is null || !ready || switchingSeed) return;
        try
        {
            // Finish earlier slider edits before applying this control change.
            if (settingsTask is not null) await settingsTask;
            await simulation.Configure(key, value);
            await module.InvokeVoidAsync("settingsChanged");
        }
        catch (JSException ex) { error = ex.Message; }
    }

    private async Task View(string key, object value)
    {
        if (!ready || module is null || switchingSeed) return;
        try { await module.InvokeVoidAsync("configure", key, value); }
        catch (JSException ex) { notice = ex.Message; }
    }

    // -----------------------------------------------------------------------------
    // Panels and town events
    // -----------------------------------------------------------------------------

    // Opening the menu normally clears the story on phones. This shortcut needs
    // to keep the decision mounted and leave the previous panel state intact.
    private void OpenRandomness() => OpenDecisionSetting("randomness");
    private void OpenDecisionSetting(string key) => decisionSetting = key;
    private void ReturnToDecision() => decisionSetting = null;

    private Task<EligibilityTrace?> LoadEligibility(int residentId, long decisionId) =>
        simulation?.Eligibility(residentId, decisionId) ?? Task.FromResult<EligibilityTrace?>(null);

    private async Task TogglePanel()
    {
        if (ConfiguringDecision) { ReturnToDecision(); return; }
        panelToggled = true;
        panelOpen = !panelOpen;
        if (panelOpen && narrow)
        {
            eventsOpen = false;
            await CloseMoment();
            if (selected is not null) await ClearSelection();
        }
    }

    private async Task ToggleEvents()
    {
        eventsOpen = !eventsOpen;
        if (!eventsOpen) return;
        await CloseMoment();
        if (narrow) panelOpen = false;
        if (selected is not null) await ClearSelection();
        if (simulation is { } host)
        {
            var current = await host.GetIncidents();
            if (ReferenceEquals(simulation, host) && !switchingSeed) incidents = current;
        }
    }

    private Task VisitEvent(SocietyIncident incident) => VisitMoment(incident.Id, simulationGeneration);

    /// <summary>
    /// Pauses at a live scene or refreshes the bulletin if it has ended.
    /// Ignores requests and replies belonging to an earlier town.
    /// </summary>
    /// <param name="id">Moment identifier from the current bulletin or renderer.</param>
    /// <param name="generation">Town generation that produced the selected moment.</param>
    /// <returns>A task that completes after the visit or expiry notice has been processed.</returns>
    [JSInvokable]
    public async Task VisitMoment(string id, int generation)
    {
        if (visiting || !ready || switchingSeed || generation != simulationGeneration ||
            simulation is not { } host || module is null) return;
        visiting = true;
        try
        {
            var visit = await host.PauseForMoment(id);
            if (!ReferenceEquals(host, simulation) || switchingSeed) return;
            if (visit is null)
            {
                var latest = await host.GetIncidents();
                if (!ReferenceEquals(host, simulation) || switchingSeed) return;
                incidents = latest;
                notice = latest.FirstOrDefault(e => e.Id == id && e.Resolved) is { } past
                    ? TownEvents.Outcome(past) : "That moment has just ended.";
                return;
            }
            paused = true;
            eventsOpen = following = cinematic = inspectorOpen = false;
            selected = null;
            inspector = null;
            moment = visit;
            if (narrow) panelOpen = false;
            await module.InvokeVoidAsync("settingsChanged");
            await View("event", visit);
        }
        catch (JSException ex) { notice = ex.Message; }
        finally { visiting = false; StateHasChanged(); }
    }

    private async Task CloseMoment()
    {
        if (moment is null) return;
        moment = null;
        await View("endMoment", true);
    }

    private string FireStatus => startingFire ? "Dispatching crews…" : stats.FireStatus;

    private async Task StartApartmentFire(string buildingId)
    {
        if (startingFire || visiting || !ready || switchingSeed || simulation is not { } host || module is null) return;
        startingFire = true;
        try
        {
            if (settingsTask is not null) await settingsTask;
            if (switchingSeed || host != simulation) return;
            var started = await host.StartApartmentFire(buildingId);
            if (switchingSeed || host != simulation) return;
            await module.InvokeVoidAsync("settingsChanged");
            if (!started)
            {
                notice = "The fire department is still on a call.";
                return;
            }
            eventsOpen = inspectorOpen = cinematic = false;
            if (narrow) panelOpen = false;
            if (selected is not null) await ClearSelection();
            await Camera(buildingId);
        }
        catch (JSException ex) { notice = ex.Message; }
        finally { startingFire = false; }
    }

    // -----------------------------------------------------------------------------
    // Clock and simulation controls
    // -----------------------------------------------------------------------------

    private static readonly (double Hour, string Label, string Hint)[] ClockStops =
    [
        (0, "12 AM", "Midnight at Ott’s Bar and wash yard"),
        (5, "5 AM", "The first edition"),
        (12, "Noon", "Lunch at Zofia’s"),
        (16, "4 PM", "The bandstand and school dismissal"),
        (20, "8 PM", "Evening on the balconies")
    ];

    private string TimeLabel => DateTime.Today.AddHours(time % 24).ToString("h:mm tt", CultureInfo.InvariantCulture);
    private string Period => time < 6 || time >= 21 ? "A quiet night" : time < 11 ? "Good morning" : time < 17 ? "Afternoon glow" : time < 20 ? "The golden hour" : "Evening lights";

    private void EndClockDrag() => draggingClock = false;

    // The slider and Town Events picker preserve the running clock. Only clock presets hold the hour.
    private Task ChangeTime(ChangeEventArgs e)
    {
        return double.TryParse(e.Value?.ToString(), CultureInfo.InvariantCulture, out var value)
            ? ChangeClock(value, false) : Task.CompletedTask;
    }

    private Task SetClock(double value) => ChangeClock(value, true);
    private Task SetScene(DailyScene scene) =>
        ChangeClock(scene.Start, hold: false, closingScene: scene.Kind == TownSimulation.BarClosing);

    /// <summary>
    /// Queues one clock edit and increments its revision so older frames cannot overwrite the selection.
    /// </summary>
    /// <param name="value">Selected time of day in decimal hours.</param>
    /// <param name="hold">Whether to turn off the day cycle and hold the selected hour.</param>
    /// <param name="closingScene">Whether to stage the bar’s closing scene in place of a normal time change.</param>
    /// <returns>A task that waits for any open visit to close and the clock change to be processed.</returns>
    private async Task ChangeClock(double value, bool hold, bool closingScene = false)
    {
        if (hold && dayCycle)
        {
            dayCycle = false;
            pendingSettings["dayCycle"] = false;
        }
        clockRevision++;
        time = value;
        pendingSettings.Remove(closingScene ? "time" : TownSimulation.BarClosing);
        var setting = closingScene ? QueueSetting(TownSimulation.BarClosing, true) : QueueSetting("time", value);
        if (moment is not null) await CloseMoment();
        await setting;
    }

    private async Task SetWeather(string value)
    {
        weather = value;
        if (value != "rain" && moment?.Kind == "rain" || value == "rain" && moment?.Kind is "concert" or "garden" or "recess" or "balcony") await CloseMoment();
        await Apply(value == "clear" ? "clearWeather" : "weather", weather);
    }

    private async Task SetSpeed(double value) { speed = value; await Apply("speed", speed); }
    private async Task ToggleDayCycle() { dayCycle = !dayCycle; await Apply("dayCycle", dayCycle); }

    private async Task TogglePause()
    {
        if (visiting) return;
        paused = !paused;
        if (!paused) await CloseMoment();
        await Apply("paused", paused);
    }

    private Task ChangeTraffic(ChangeEventArgs e) => int.TryParse(e.Value?.ToString(), out var value) ? QueueSetting("traffic", traffic = value) : Task.CompletedTask;
    private Task ChangePeople(ChangeEventArgs e) => int.TryParse(e.Value?.ToString(), out var value) ? QueueSetting("people", people = value) : Task.CompletedTask;

    private async Task ChangeSociety(ChangeEventArgs e, string key)
    {
        if (!double.TryParse(e.Value?.ToString(), CultureInfo.InvariantCulture, out var value)) return;
        if (key == "randomness") randomness = value;
        if (key == "baseRecall") baseRecall = value;
        if (key == "travelVariation") travelVariation = value;
        if (key == "sociability") sociability = value;
        if (key == "eventFrequency") eventFrequency = value;
        await QueueSetting(key, value);
    }

    // -----------------------------------------------------------------------------
    // Display and workers
    // -----------------------------------------------------------------------------

    private async Task ChangeBubbles(ChangeEventArgs e)
    {
        if (e.Value is string value && value is "off" or "all" or "events")
            await View("bubbles", bubbles = value);
    }

    private Task ChangeDebug(ChangeEventArgs e) => SetLens(e.Value?.ToString() ?? "none");

    private async Task SetLens(string mode)
    {
        debugMode = mode;
        if (narrow && mode != "none") panelOpen = false;
        await Apply("debug", mode);
    }

    private async Task ChangeQuality(ChangeEventArgs e)
    {
        var value = e.Value?.ToString();
        if (value is not ("auto" or "full" or "efficient") || module is null || !ready) return;
        try { await module.InvokeVoidAsync("configure", "quality", value); quality = value; }
        catch (JSException ex) { notice = ex.Message; }
    }

    private async Task ChangeWorkers(ChangeEventArgs e)
    {
        if (changingWorkers || module is null || simulation?.IsWorker != true) return;
        if (!int.TryParse(e.Value?.ToString(), out var count) || count is < 1 or > 8)
        { notice = "Choose from 1 to 8 life workers."; return; }
        changingWorkers = true;
        try { await module.InvokeVoidAsync("configureLifeWorkers", count); workerCount = count; }
        catch (JSException ex) { notice = $"The worker count was not changed: {ex.Message}"; Console.WriteLine(notice); }
        finally { changingWorkers = false; }
    }

    // -----------------------------------------------------------------------------
    // Saved towns and seed changes
    // -----------------------------------------------------------------------------

    private const string SaveWarning = "Memories could not be saved. Your town is still open. Check available browser storage and retry.";

    // Returning via the in-game seed field reopens the copy selected at startup.
    private string? SlotFor(int value) => launch?.Options.Seed == value ? launch.Slot : null;

    /// <summary>
    /// Prepares a new town with its own saved memories and the current controls.
    /// Switches the renderer only after the old town’s history has been saved.
    /// </summary>
    /// <param name="e">Seed control change containing an integer from 1 through <see cref="TownSetupOptions.MaxSeed"/>.</param>
    /// <returns>A task that completes after the switch is handled and any suspended simulation is resumed.</returns>
    private async Task ChangeSeed(ChangeEventArgs e)
    {
        if (visiting || switchingSeed || !ready || module is null || simulation is null) return;
        if (!int.TryParse(e.Value?.ToString(), out var value) || value is < 1 or > TownSetupOptions.MaxSeed)
        {
            notice = $"Choose a seed from 1 to {TownSetupOptions.MaxSeed:N0}.";
            seedControlVersion++;
            return;
        }
        if (value == seed) return;
        snapshot?.Close();
        switchingSeed = true;
        Loading("Preparing another Maplewood…", 1);
        var previous = simulation;
        try
        {
            if (settingsTask is not null) await settingsTask;
            await module.InvokeVoidAsync("suspendSimulation");
            var histories = await module.InvokeAsync<TownStart.SavedTown[]>("listTowns", value);
            var saved = histories.FirstOrDefault(t => t.Slot == SlotFor(value));
            var options = new TownSetupOptions(value, people, traffic, sociability, randomness,
                saved?.Options().Profile ?? default, baseRecall, travelVariation);
            var next = previous.IsWorker ? await LifeHost.CreateWorkerAsync(module, options) : LifeHost.Local(options);
            try
            {
                Loading("Restoring saved memories…", 2);
                if (!await RestoreMemories(next, value, SlotFor(value), saved?.Revision)) return;
                foreach (var pair in new (string Key, object Value)[] {
                    ("time", time), ("speed", speed), ("paused", paused), ("dayCycle", dayCycle),
                    ("traffic", traffic), ("people", people), ("weather", weather), ("randomness", randomness),
                    ("baseRecall", baseRecall), ("travelVariation", travelVariation),
                    ("sociability", sociability), ("eventFrequency", eventFrequency), ("debug", debugMode) })
                    await next.Configure(pair.Key, pair.Value);
                // If the final save fails, the renderer can still resume the previous town.
                if (!await SaveMemories(true)) return;
                var localSnapshot = next.IsWorker ? null : next.AdvanceLocalRenderer(0);
                stats = await module.InvokeAsync<TownStats>("resetSimulation", next.Worker, localSnapshot, value);
                lastSave = stats.Elapsed;
                simulation = next;
                seed = value;
                profile = options.Profile;
                simulationGeneration++;
                clockRevision = 0;
                draggingClock = false;
                memoryWritable = true;
                ReturnToDecision();
                selected = null; inspector = null; moment = null; incidents = [];
                following = cinematic = eventsOpen = false;
                notice = null;
            }
            finally { if (!ReferenceEquals(next, simulation)) await next.DisposeAsync(); }
            try { await previous.DisposeAsync(); }
            catch (JSException ex) { Console.WriteLine(ex); }
        }
        catch (Exception ex) { notice = $"The new town could not be opened. {ex.Message}"; Console.WriteLine(ex); }
        finally
        {
            switchingSeed = false;
            seedControlVersion++;
            try { await module.InvokeVoidAsync("resumeSimulation"); }
            catch (JSException ex) { error = ex.Message; }
        }
    }

    /// <summary>Loads browser storage for the requested seed and restores it through the target host.</summary>
    /// <param name="target">Town that will receive the saved resident history.</param>
    /// <param name="targetSeed">Seed identifying the history in browser storage.</param>
    /// <param name="slot">Selected history, or null for the original.</param>
    /// <param name="revision">Required version when restoring an existing save, including legacy version zero.</param>
    /// <returns>False if the history could not be safely restored.</returns>
    private async Task<bool> RestoreMemories(LifeHost target, int targetSeed, string? slot, long? revision)
    {
        if (module is null) return false;
        try
        {
            if (target.IsWorker) await module.InvokeVoidAsync("restoreWorker", target.Worker, targetSeed, slot, revision);
            else
            {
                var json = await module.InvokeAsync<string?>("loadMemory", targetSeed, slot, revision);
                if (!string.IsNullOrEmpty(json)) await target.ImportMemory(json);
                else if (revision.HasValue) return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            notice = "Saved memories could not be opened. The original history is protected. Check browser storage and reload.";
            Console.WriteLine(ex);
            return false;
        }
    }

    /// <summary>
    /// Serializes save requests for the active town and disables further writes if another tab has saved a newer copy.
    /// </summary>
    /// <param name="seedSwitch">Whether this request is the outgoing town’s final save during a seed change.</param>
    /// <returns>A task yielding true only after the history is stored successfully.</returns>
    private async Task<bool> SaveMemories(bool seedSwitch = false)
    {
        await saveLock.WaitAsync();
        try
        {
            // A save immediately after a slider edit must capture the same values in the town and its setup.
            if (settingsTask is not null) await settingsTask;
            if (switchingSeed && !seedSwitch || module is null || simulation is null) return false;
            if (!memoryWritable)
            {
                notice = "The original history is protected. Reload with storage available before changing seeds.";
                return false;
            }
            var host = simulation;
            var at = stats.Elapsed;
            var optionsJson = new TownSetupOptions(seed, people, traffic, sociability, randomness, profile,
                baseRecall, travelVariation).ToJson();
            if (host.IsWorker) await module.InvokeVoidAsync("saveWorker", host.Worker, seed, SlotFor(seed), optionsJson);
            else await module.InvokeVoidAsync("saveMemory", seed, await host.ExportMemory(), SlotFor(seed), optionsJson);
            lastSave = at;
            if (notice == SaveWarning) notice = null;
            return true;
        }
        catch (Exception ex)
        {
            if (ex.Message.Contains("Another tab saved this town"))
            {
                memoryWritable = false;
                notice = "Another tab saved or deleted this town. This copy will stay open without saving. Reload to check saved simulations.";
            }
            else notice = SaveWarning;
            Console.WriteLine(ex);
            return false;
        }
        finally { saveLock.Release(); }
    }

    [JSInvokable] public async Task SaveNow()
    {
        if (ready && !switchingSeed) { await SaveMemories(); await InvokeAsync(StateHasChanged); }
    }

    // -----------------------------------------------------------------------------
    // Camera and navigation
    // -----------------------------------------------------------------------------

    private async Task ToggleCinematic() { cinematic = !cinematic; following = false; await View("cinematic", cinematic); }

    private async Task ChoosePlace(string place)
    {
        await CloseMoment();
        eventsOpen = false;
        if (narrow) panelOpen = false;
        if (place is "square" or "mainstreet" or "station" or "district" or "northend")
        {
            if (selected is not null) await ClearSelection();
            await Camera(place);
        }
        else await RelatedStory(place);
    }

    private async Task Camera(string view) { following = false; cinematic = false; await View("view", view); }
    private async Task ZoomIn() => await View("zoom", 1.25);
    private async Task ZoomOut() => await View("zoom", 0.8);

    private async Task FindWindow(int id) { following = cinematic = false; await View("window", id); }
    private async Task VisitApartment(int id) { following = cinematic = false; await View("apartment", id); }

    private async Task VisitSelected() { if (selected is not null) await View("visit", selected.Id); }
    private async Task FollowSelected() { following = !following; cinematic = false; await View("follow", following ? selected?.Id ?? "" : ""); }

    // -----------------------------------------------------------------------------
    // Stories and inspection
    // -----------------------------------------------------------------------------

    private async Task RelatedStory(string id) { following = cinematic = false; await View("story", id); }
    private async Task ClearSelection() { selected = null; inspector = null; following = false; await View("follow", ""); await View("clearSelection", true); }

    [JSInvokable] public async Task ShowStory(TownStory story)
    {
        if (switchingSeed) return;
        await CloseMoment();
        selected = story; following = cinematic = eventsOpen = inspectorOpen = false; inspector = null;
        if (narrow) panelOpen = false;
        StateHasChanged();
        await RefreshStory();
        StateHasChanged();
    }

    private async Task ToggleInspector()
    {
        inspectorOpen = !inspectorOpen;
        await RefreshStory();
    }

    private async Task RefreshStory()
    {
        if (selected is not { } story || simulation is not { } host ||
            !(story.Id.StartsWith("car-") || story.Id.StartsWith("person-"))) return;
        var detailed = inspectorOpen;
        var report = await host.Inspect(story.Id, detailed, graph: story.Id.StartsWith("person-"));
        // The user may have switched towns, selected another story or closed the inspector.
        if (ReferenceEquals(host, simulation) && ReferenceEquals(story, selected) && detailed == inspectorOpen)
            inspector = report;
    }

    // -----------------------------------------------------------------------------
    // JavaScript callbacks
    // -----------------------------------------------------------------------------

    [JSInvokable] public async Task<InspectorReport?> GetIntelligence(string id) => simulation is null ? null : await simulation.Inspect(id);
    [JSInvokable] public async Task<SocietyIncident[]> GetIncidents() => simulation is null ? [] : await simulation.GetIncidents();
    [JSInvokable] public async Task SetSimulationFocus(double x, double z) { if (simulation is not null) await simulation.SetFocus(x, z); }

    /// <summary>
    /// Accepts a renderer frame for the active town, refreshes the selection and incidents,
    /// and saves resident history when due. Stale clock revisions cannot move the time control.
    /// </summary>
    /// <param name="value">Frame statistics, town generation, clock revision, and selection data from the renderer.</param>
    /// <returns>A task that completes after the frame is processed or ignored.</returns>
    [JSInvokable] public async Task UpdateStats(TownStats value)
    {
        if (value.Generation != simulationGeneration || switchingSeed || simulation is null) return;
        // An occupant can leave while an earlier inspection is still in flight.
        // Keep the latest buttons even if the town pauses on this frame.
        var story = selected?.Id == value.SelectedId ? selected : null;
        if (story is not null)
        {
            story.Status = value.SelectedStatus;
            story.Visitors = value.Visitors;
            story.Directory = value.Directory;
        }
        if (refreshing) return;
        refreshing = true;
        var host = simulation;
        try
        {
            stats = value;
            // Worker replies can arrive after a newer edit has already moved
            // the thumb. Only accept a frame that includes our latest edit.
            if (dayCycle && !draggingClock && value.ClockRevision == clockRevision) time = value.Time;
            if (story is not null && !ConfiguringDecision)
            {
                if (snapshot?.IsOpen == true) await snapshot.RefreshLive();
                else await RefreshStory();
                if (!ReferenceEquals(host, simulation) || switchingSeed) return;
            }
            var latest = await host.GetIncidents();
            if (!ReferenceEquals(host, simulation) || switchingSeed) return;
            incidents = latest;
            if (memoryWritable && value.Elapsed - lastSave >= 30 && DateTime.UtcNow >= retryAfter)
            {
                if (!await SaveMemories()) retryAfter = DateTime.UtcNow.AddSeconds(10);
            }
        }
        finally { refreshing = false; StateHasChanged(); }
    }

    [JSInvokable] public async Task Shortcut(string key)
    {
        if (!ready || switchingSeed) return;
        switch (key)
        {
            case " ": await TogglePause(); break;
            case "+": await ZoomIn(); break;
            case "-": await ZoomOut(); break;
            case "Escape":
                if (ConfiguringDecision) ReturnToDecision();
                else if (snapshot?.IsOpen == true) await snapshot.Collapse();
                else if (moment is not null) await CloseMoment();
                else if (eventsOpen) eventsOpen = false;
                else if (selected is not null) await ClearSelection();
                else if (panelOpen) await TogglePanel();
                break;
        }
        StateHasChanged();
    }

    [JSInvokable] public void CameraChanged() { cinematic = false; following = false; StateHasChanged(); }
    [JSInvokable] public void SetExploring(bool value) { exploring = value; StateHasChanged(); }
    [JSInvokable] public void SetNarrowScreen(bool value) { narrow = value; if (!panelToggled || value && (eventsOpen || selected is not null)) panelOpen = !value; StateHasChanged(); }

    [JSInvokable] public async Task<Snapshot> Advance(double delta) => await (simulation ?? throw new InvalidOperationException("Life engine is not initialized.")).Advance(delta);
    [JSInvokable] public string AdvanceLocalRenderer(double delta) => (simulation ?? throw new InvalidOperationException("Life engine is not initialized.")).AdvanceLocalRenderer(delta);

    [JSInvokable]
    public double? FountainDisplayDuration(double? previousTime, double previousElapsed,
        double time, double elapsed, bool clockChanged) =>
        Fountain.DisplayDuration(previousTime, previousElapsed, time, elapsed, clockChanged);

    [JSInvokable] public void ReportFailure(string message) { error = message; StateHasChanged(); }
    [JSInvokable] public void WorkerFailure(string message) { workerCount = 1; notice = message; Console.WriteLine(message); StateHasChanged(); }
    [JSInvokable] public void ComputeStatus(string status) { computeStatus = status; StateHasChanged(); }

    // -----------------------------------------------------------------------------
    // Data structures
    // -----------------------------------------------------------------------------

    public sealed class TownStory
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Kind { get; set; } = "";
        public string Description { get; set; } = "";
        public string Status { get; set; } = "";
        public string Hours { get; set; } = "";
        public string Visitors { get; set; } = "";
        public bool Followable { get; set; }
        public AddressBook.Directory? Directory { get; set; }
    }

    public sealed class TownStats
    {
        public AddressBook.Directory? Directory { get; set; }
        public int People { get; set; } = 240;
        public int Outside { get; set; }
        public int Home { get; set; }
        public int Sleeping { get; set; }
        public int Vehicles { get; set; } = 60;
        public double Time { get; set; } = TownSimulation.StartHour;
        public double Elapsed { get; set; }
        public int Generation { get; set; }
        public int ClockRevision { get; set; }
        public string Weather { get; set; } = TownSimulation.StartWeather;
        public string FireStatus { get; set; } = "";
        public string SelectedId { get; set; } = "";
        public string SelectedStatus { get; set; } = "";
        public string EmptyLens { get; set; } = "";
        public string Visitors { get; set; } = "";
    }

    // -----------------------------------------------------------------------------
    // Cleanup
    // -----------------------------------------------------------------------------

    public async ValueTask DisposeAsync()
    {
        if (helpModule is not null)
        {
            try
            {
                if (helpController is not null) { await helpController.InvokeVoidAsync("dispose"); await helpController.DisposeAsync(); }
                await helpModule.DisposeAsync();
            }
            catch (JSException ex) { Console.WriteLine($"Control help cleanup failed: {ex.Message}"); }
        }
        if (simulation is not null)
        {
            try { await simulation.DisposeAsync(); }
            catch (JSException ex) { Console.WriteLine($"Life worker cleanup failed: {ex.Message}"); }
        }
        if (module is not null)
        {
            try { await module.InvokeVoidAsync("dispose"); await module.DisposeAsync(); }
            catch (JSException ex) { Console.WriteLine($"Town renderer cleanup failed: {ex.Message}"); }
        }
        reference?.Dispose();
    }
}
