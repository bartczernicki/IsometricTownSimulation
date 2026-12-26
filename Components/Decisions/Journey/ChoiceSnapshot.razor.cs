using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Workers;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace IsometricTownSimulation.Components.Decisions.Journey;

/// <summary>Tracks a resident's live decisions and keeps a selected decision in view while the town advances.</summary>
public partial class ChoiceSnapshot : IDisposable
{
    [Parameter, EditorRequired] public LifeHost Host { get; set; } = default!;
    [Parameter, EditorRequired] public IJSObjectReference Module { get; set; } = default!;
    [Parameter, EditorRequired] public InspectorReport Report { get; set; } = default!;
    [Parameter, EditorRequired] public string Name { get; set; } = "";
    [Parameter] public int Seed { get; set; }
    [Parameter] public EventCallback OnClose { get; set; }

    public bool IsOpen { get; private set; }
    private string FirstName => Name.Split(' ')[0];
    private bool pinned, loading, focusToggle, reveal, revealDetails;
    private ElementReference expandButton, closeButton, panel;
    private int revision;
    private IReadOnlyList<DecisionRecord> history = [];
    private DecisionRecord? choice;
    private DecisionTimeline? timeline;
    private DecisionForecast? forecast;
    private string? comparison, message;
    private const string ExpiredDecision = "That decision is no longer available. Showing the newest decision.";

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (focusToggle)
        {
            focusToggle = false;
            await (IsOpen ? closeButton : expandButton).FocusAsync();
        }
        if (IsOpen && reveal && choice is not null)
        {
            var details = revealDetails;
            reveal = revealDetails = false;
            try { await Module.InvokeVoidAsync("revealDecision", panel, details); }
            catch (JSException error) { Console.WriteLine(error.Message); }
        }
    }

    private async Task Open(long? id = null)
    {
        IsOpen = focusToggle = true;
        await Refresh(id);
    }

    // UpdateStats drives both layouts. A pinned history stays readable as the town advances.
    public Task RefreshLive() => IsOpen && !pinned && !loading ? Refresh(automatic: true) : Task.CompletedTask;

    private Task Resume()
    {
        pinned = false;
        reveal = true;
        return Refresh();
    }

    private async Task Refresh(long? requested = null, bool automatic = false)
    {
        var request = ++revision;
        loading = true;
        var resident = Report.Id;
        InspectorReport? report;
        try
        {
            report = await Host.Inspect(resident, true, graph: true);
            if (request != revision) return;
            if (report is null || report.Id != resident)
                throw new InvalidOperationException("Resident unavailable.");
            // Before the 16-record window shifts, keep the current snapshot if the reader
            // scrolled away. Ordinary updates to the same commitment never move the panel.
            if (automatic && choice is not null && report.DecisionHistory?.FirstOrDefault()?.DecisionId != choice.DecisionId)
            {
                var following = await Module.InvokeAsync<bool>("viewingCurrentDecision", panel);
                if (request != revision) return;
                if (!following) { Pin(); return; }
            }
        }
        catch (Exception error)
        {
            if (request != revision) return;
            Console.WriteLine(error.Message);
            message = choice is null ? "Couldn’t load decisions. Try Refresh." : "Refresh failed. Showing the last update.";
            return;
        }
        finally { if (request == revision) loading = false; }

        var wanted = requested ?? (pinned ? choice?.DecisionId : null);
        history = report.DecisionHistory ?? [];
        timeline = DecisionTimeline.Build(history);
        forecast = report.Forecast;
        var next = history.FirstOrDefault(d => d.DecisionId == wanted) ?? history.FirstOrDefault();
        var changed = choice?.DecisionId != next?.DecisionId;
        if (changed)
        {
            comparison = null;
            reveal = true;
        }
        choice = next;
        var expired = wanted.HasValue && wanted != next?.DecisionId;
        pinned = !expired && (pinned || requested.HasValue && next != history.FirstOrDefault());
        // Let the reader see why the selection moved, even across rapid live updates.
        if (expired || automatic && !changed && message == ExpiredDecision) message = ExpiredDecision;
        else message = next is null ? $"Waiting for {FirstName}’s first decision." : null;
    }

    private void Pick(ChangeEventArgs args)
    {
        if (long.TryParse(args.Value?.ToString(), out var id)) Select(id);
    }

    private void Pin()
    {
        revision++;
        loading = false;
        pinned = true;
        message = null;
    }

    private void Select(long id, bool showDetails = false)
    {
        if (history.FirstOrDefault(d => d.DecisionId == id) is not { } selected) return;
        Pin();
        if (choice?.DecisionId != id) comparison = null;
        choice = selected;
        revealDetails = showDetails;
        reveal = true;
    }

    private void Compare(string? id)
    {
        Pin();
        comparison = id;
    }

    public async Task Collapse()
    {
        Close();
        focusToggle = true;
        await OnClose.InvokeAsync();
    }

    public void Close()
    {
        revision++;
        IsOpen = pinned = loading = reveal = revealDetails = false;
        choice = null;
        history = [];
        timeline = null;
        forecast = null;
        comparison = message = null;
    }

    public void Dispose() => Close();
}
