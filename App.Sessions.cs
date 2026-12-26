using IsometricTownSimulation.Components.Startup;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Workers;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace IsometricTownSimulation;

public partial class App
{
    private const string SaveWarning = "This simulation couldn’t be saved. Your town is still open. Check available browser storage and retry.";
    private const string SaveConflict = "Another tab saved or deleted this town. This copy will stay open without saving. Reload to check saved simulations.";
    private int seedControlVersion;
    private bool checkingSeed, showSeedChoice, focusSeed;
    private ElementReference seedInput, seedDialog;
    private TownStart.SavedTown[] seedChoices = [];
    private string? lastSavedAt;
    private TownSetupOptions CurrentOptions(int value) =>
        new(value, people, traffic, sociability, randomness, profile, baseRecall, travelVariation);

    private TownPlayback CurrentPlayback() => new()
    {
        Weather = weather, EventFrequency = eventFrequency, Speed = speed, Paused = paused, DayCycle = dayCycle
    };

    // Commit the controls and save key together, only once the new host is ready.
    private void Activate(TownStart.Launch choice, TownPlayback playback)
    {
        launch = choice;
        (seed, people, traffic, sociability, randomness, profile, baseRecall, travelVariation) = choice.Options;
        weather = playback.Weather;
        eventFrequency = playback.EventFrequency;
        speed = playback.Speed;
        paused = playback.Paused;
        dayCycle = playback.DayCycle;
        lastSavedAt = choice.History?.SavedDate;
        memoryWritable = true;
        retryAfter = default;
    }

    /// <summary>Restore the same version of the controls and memories on either simulation host.</summary>
    private static async Task<TownPlayback> RestoreTown(IJSObjectReference renderer, LifeHost host, TownStart.SavedTown saved)
    {
        try
        {
            var playback = saved.Playback ?? await renderer.InvokeAsync<TownPlayback>("loadPlayback", saved.Seed, saved.Slot, saved.Revision);
            await playback.ApplyTo(host);
            if (host.IsWorker)
                await renderer.InvokeVoidAsync("restoreWorker", host.Worker, saved.Seed, saved.Slot, saved.Revision);
            else
            {
                var json = await renderer.InvokeAsync<string>("loadMemory", saved.Seed, saved.Slot, saved.Revision);
                await host.ImportMemory(json);
            }
            return playback;
        }
        catch (JSException ex)
        {
            throw new InvalidDataException($"Could not restore {saved.Kind} for Simulation Seed {saved.Seed}.", ex);
        }
    }

    private async Task ChangeSeed(ChangeEventArgs e)
    {
        if (checkingSeed || visiting || switchingTown || !ready || module is null || seedChoices.Length > 0) return;
        if (!int.TryParse(e.Value?.ToString(), out var value) || value is < 1 or > TownSetupOptions.MaxSeed)
        {
            notice = $"Enter a whole number from 1 to {TownSetupOptions.MaxSeed:N0} for Simulation Seed.";
            seedControlVersion++;
            return;
        }
        if (value == seed) return;
        checkingSeed = true;
        try
        {
            var histories = await module.InvokeAsync<TownStart.SavedTown[]>("listTowns", value);
            if (histories.Length == 0)
            {
                await SwitchTown(TownStart.Launch.Fresh(CurrentOptions(value), separate: false));
                return;
            }
            foreach (var town in histories) town.ReadSettings();
            seedChoices = histories;
            showSeedChoice = true;
        }
        catch (JSException ex)
        {
            notice = "Couldn’t check saved simulations. Your current town is still open.";
            Console.WriteLine(ex);
        }
        finally
        {
            checkingSeed = false;
            seedControlVersion++;
        }
    }

    private void CancelSeed()
    {
        seedChoices = [];
        focusSeed = true;
    }

    private async Task SwitchTown(TownStart.Launch choice)
    {
        if (visiting || switchingTown || !ready || module is null || simulation is null) return;
        seedChoices = [];
        snapshot?.Close();
        switchingTown = true;
        Loading("Preparing another Maplewood…", 1);
        var previous = simulation;
        try
        {
            if (settingsTask is not null) await settingsTask;
            await module.InvokeVoidAsync("suspendSimulation");
            var next = previous.IsWorker ? await LifeHost.CreateWorkerAsync(module, choice.Options) : LifeHost.Local(choice.Options);
            try
            {
                TownPlayback playback;
                if (choice.History is { } saved)
                {
                    Loading("Restoring saved memories…", 2);
                    playback = await RestoreTown(module, next, saved);
                }
                else
                {
                    // A fresh seed carries the current controls and clock, never another town's memories.
                    playback = CurrentPlayback();
                    await playback.ApplyTo(next);
                    await next.Configure("time", time);
                }
                await next.Configure("debug", debugMode);
                if (!await SaveMemories(finalSave: true)) return;
                var localSnapshot = next.IsWorker ? null : next.AdvanceLocalRenderer(0);
                stats = await module.InvokeAsync<TownStats>("resetSimulation", next.Worker, localSnapshot, choice.Options.Seed);
                simulation = next;
                Activate(choice, playback);
                time = stats.Time;
                lastSave = stats.Elapsed;
                simulationGeneration++;
                clockRevision = 0;
                draggingClock = false;
                ReturnToDecision();
                selected = null; inspector = null; moment = null; incidents = [];
                following = cinematic = eventsOpen = false;
                notice = null;
            }
            finally { if (!ReferenceEquals(next, simulation)) await next.DisposeAsync(); }
            try { await previous.DisposeAsync(); }
            catch (JSException ex) { Console.WriteLine(ex); }
        }
        catch (Exception ex)
        {
            notice = "Couldn’t open that simulation. Its save may have changed in another tab. Your current town is still open.";
            Console.WriteLine(ex);
        }
        finally { await ResumeTown(); }
    }

    private async Task SaveAndReturn()
    {
        if (!ready || checkingSeed || switchingTown || visiting || module is null || seedChoices.Length > 0) return;
        switchingTown = true;
        Loading("Saving your simulation…", 1);
        try
        {
            if (settingsTask is not null) await settingsTask;
            await module.InvokeVoidAsync("suspendSimulation");
            if (await SaveMemories(finalSave: true))
            {
                // Leave the host suspended until navigation, including the visibilitychange callback.
                Navigation.NavigateTo(Navigation.BaseUri, forceLoad: true, replace: true);
                return;
            }
        }
        catch (JSException ex) { notice = SaveWarning; Console.WriteLine(ex); }
        await ResumeTown();
    }

    private async Task ResumeTown()
    {
        try { if (module is not null) await module.InvokeVoidAsync("resumeSimulation"); }
        catch (JSException ex) { error = ex.Message; }
        finally { switchingTown = false; }
    }

    /// <summary>Serialize autosaves and final saves, updating the displayed time only after commit.</summary>
    private async Task<bool> SaveMemories(bool finalSave = false)
    {
        await saveLock.WaitAsync();
        try
        {
            if (settingsTask is not null) await settingsTask;
            if (switchingTown && !finalSave || module is null || simulation is null || launch is null) return false;
            if (!memoryWritable)
            {
                notice = SaveConflict;
                return false;
            }
            var host = simulation;
            var at = stats.Elapsed;
            var optionsJson = CurrentOptions(seed).ToJson();
            var playback = CurrentPlayback();
            var savedAt = host.IsWorker
                ? await module.InvokeAsync<long>("saveWorker", host.Worker, seed, launch.Slot, optionsJson, playback)
                : await module.InvokeAsync<long>("saveMemory", seed, await host.ExportMemory(), launch.Slot, optionsJson, playback);
            lastSavedAt = TownStart.FormatSaveTime(savedAt);
            lastSave = at;
            if (notice == SaveWarning) notice = null;
            return true;
        }
        catch (Exception ex)
        {
            if (ex.Message.Contains("Another tab saved this town"))
            {
                memoryWritable = false;
                notice = SaveConflict;
            }
            else notice = SaveWarning;
            Console.WriteLine(ex);
            return false;
        }
        finally { saveLock.Release(); }
    }

    [JSInvokable] public async Task SaveNow()
    {
        if (ready && !switchingTown) { await SaveMemories(); await InvokeAsync(StateHasChanged); }
    }
}
