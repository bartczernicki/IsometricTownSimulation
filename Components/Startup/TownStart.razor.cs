using System.Globalization;
using IsometricTownSimulation.Intelligence;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;

namespace IsometricTownSimulation.Components.Startup;

/// <summary>Edits a reproducible draft without creating a simulation, loading memories or advancing time.</summary>
public partial class TownStart
{
    /// <summary>Specifies which population to create and whether to restore a particular history.</summary>
    /// <param name="Options">Resolved settings shared by the preview and both simulation hosts.</param>
    /// <param name="Slot">Separate history identifier, or null for the original numeric seed key.</param>
    /// <param name="History">The exact save selected for resume, or null for a new town.</param>
    public sealed record Launch(TownSetupOptions Options, string? Slot, SavedTown? History = null)
    {
        public static Launch Fresh(TownSetupOptions options, bool separate) =>
            new(options, separate ? Guid.NewGuid().ToString("N") : null);
    }

    // The short code identifies a copy in both the picker and town controls.
    // Storage and revision checks always use the complete slot.
    internal static string HistoryLabel(string? slot) => slot is null
        ? "Original" : $"Copy {slot[..Math.Min(6, slot.Length)].ToUpperInvariant()}";

    internal static string? FormatSaveTime(long savedAt) =>
        savedAt > 0 && savedAt <= DateTimeOffset.MaxValue.ToUnixTimeMilliseconds()
            ? DateTimeOffset.FromUnixTimeMilliseconds(savedAt).LocalDateTime.ToString("MMM d, yyyy 'at' h:mm:ss tt", CultureInfo.InvariantCulture)
            : null;

    [Parameter, EditorRequired] public required Func<Launch, Task<bool>> OnStart { get; set; }

    /// <summary>Small browser storage entry used to choose a history before loading resident memories.</summary>
    public sealed class SavedTown
    {
        public int Seed { get; set; }
        public string? Slot { get; set; }
        public double Hour { get; set; }
        public long SavedAt { get; set; }
        public string? OptionsJson { get; set; }
        public TownPlayback? Playback { get; set; }
        public long Revision { get; set; }
        public string Key => $"{Seed}-{Slot}";
        public string Kind => HistoryLabel(Slot);
        internal ElementReference DeleteButton { get; set; }
        public string Clock => DateTime.Today.AddHours(Hour).ToString("h:mm tt", CultureInfo.InvariantCulture);
        public string? SavedDate => FormatSaveTime(SavedAt);
        public TownSetupOptions? Settings { get; private set; }

        // A damaged settings record must not block access to the other towns or to Delete.
        internal void ReadSettings()
        {
            try { Settings = Options(); }
            catch (Exception ex) when (ex is InvalidDataException or System.Text.Json.JsonException or ArgumentOutOfRangeException)
            {
                Settings = null;
            }
        }

        /// <summary>Recovers the saved population profile, defaulting older numeric histories to uniform draws.</summary>
        /// <returns>The generation settings associated with this history.</returns>
        /// <exception cref="InvalidDataException">The history identifies a different seed.</exception>
        public TownSetupOptions Options()
        {
            var options = OptionsJson is null ? new TownSetupOptions(Seed) : TownSetupOptions.FromJson(OptionsJson);
            if (options.Seed != Seed) throw new InvalidDataException("The saved settings belong to another town.");
            return options;
        }
    }

    private static readonly TownSetupOptions Defaults = new();
    private static readonly TownTrait[] Traits = Enum.GetValues<TownTrait>();
    private static readonly string[] Activities = ["Eat", "Rest", "Socialize", "Read", "Explore"];
    private enum View { Menu, Continue, Configure }
    private View view;
    private const string Checking = "Checking saved simulations…";
    private string? busy = Checking, status;
    private SavedTown? pendingDelete;
    private bool Locked => busy is not null || pendingDelete is not null;
    private ElementReference title, cancelButton, menuButton, configureButton, continueButton;
    private Func<ElementReference>? focusAfterRender;
    private SavedTown[] towns = [];
    private string? warning, validation;
    private TownSetupOptions draft = Defaults;
    private TownTrait trait = TownTrait.Extraversion;
    private TownSetupPreview? cachedPreview;
    private TownSetupPreview Preview => cachedPreview ??= TownSetupPreview.Create(draft, trait);
    private string seedText = Number(Defaults.Seed), peopleText = Number(Defaults.People), trafficText = Number(Defaults.Traffic);
    private double social = Defaults.Sociability, randomness = Defaults.Randomness;
    private DistributionProfile profile;

    private DistributionShape Shape
    {
        get => profile[trait];
        set => profile = profile.With(trait, value);
    }

    private string ProfileSummary => profile.CustomCount switch
    {
        0 => "Default distributions",
        1 => "1 custom distribution",
        var count => $"{count} custom distributions"
    };

    private string HistogramLabel => NameOf(trait) + ". " + string.Join(". ", Preview.Counts.Select(
        (value, i) => $"{Number(i / 5d)} to {Number((i + 1) / 5d)}, {value} neighbors"));

    protected override async Task OnInitializedAsync()
    {
        await RefreshTowns();
        busy = null;
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (focusAfterRender is not { } focus) return;
        focusAfterRender = null;
        await focus().FocusAsync();
    }

    // Browsing never loads memories, changes the draft or starts a simulation.
    private async Task RefreshTowns(View? destination = null)
    {
        warning = null;
        try
        {
            await using var storage = await JS.InvokeAsync<IJSObjectReference>("import", "./js/town-storage.js");
            towns = await storage.InvokeAsync<SavedTown[]>("listTowns");
            if ((destination ?? view) != View.Menu)
                foreach (var town in towns) town.ReadSettings();
        }
        catch (JSException)
        {
            towns = [];
            warning = "Saved simulations are unavailable. You can start a new simulation or reload to retry.";
        }
    }

    private async Task Navigate(View destination)
    {
        if (Locked) return;
        var previous = view;
        busy = Checking;
        status = null;
        await RefreshTowns(destination);
        view = destination;
        busy = null;
        focusAfterRender = () => view != View.Menu ? title :
            previous == View.Continue && towns.Length > 0 ? continueButton : configureButton;
    }

    /// <summary>Start from the chosen defaults or draft and keep every existing history, even for this seed.</summary>
    private async Task Fresh(TownSetupOptions options)
    {
        if (Locked || (view == View.Configure && validation is not null)) return;
        busy = Checking;
        await RefreshTowns();
        var separate = warning is not null || towns.Any(t => t.Seed == options.Seed);
        await OnStart(Launch.Fresh(options, separate));
    }

    private async Task Resume(SavedTown town)
    {
        if (Locked || town.Settings is null) return;
        busy = "Opening saved simulation…";
        status = warning = null;
        if (await OnStart(new Launch(town.Settings, town.Slot, town))) return;
        await RefreshTowns();
        warning ??= "This simulation couldn’t be opened. It may have changed or been deleted in another tab. Check the refreshed list.";
        busy = null;
        focusAfterRender = () => title;
    }

    private void AskDelete(SavedTown town)
    {
        if (Locked) return;
        status = warning = null;
        pendingDelete = town;
        focusAfterRender = () => cancelButton;
    }

    private void CancelDelete()
    {
        if (busy is not null || pendingDelete is not { } town) return;
        pendingDelete = null;
        focusAfterRender = () => town.DeleteButton;
    }

    private void HandleKey(KeyboardEventArgs e)
    {
        if (e.Key == "Escape") CancelDelete();
    }

    private async Task ConfirmDelete()
    {
        if (busy is not null || pendingDelete is not { } town) return;
        busy = "Deleting saved simulation…";
        var index = Array.IndexOf(towns, town);
        try
        {
            await using var storage = await JS.InvokeAsync<IJSObjectReference>("import", "./js/town-storage.js");
            await storage.InvokeVoidAsync("deleteTown", town.Seed, town.Slot, town.Revision);
            status = $"Deleted {town.Kind} for Simulation Seed {town.Seed}.";
        }
        catch (JSException ex) { Console.WriteLine(ex); }
        pendingDelete = null;
        await RefreshTowns();
        busy = null;
        if (status is null)
            warning ??= "Couldn’t delete this simulation. It may have changed or been deleted in another tab. Check the refreshed list.";
        focusAfterRender = () => warning is not null || (towns.Length == 0 && view == View.Configure)
            ? title : towns.Length == 0 ? menuButton : towns[Math.Min(index, towns.Length - 1)].DeleteButton;
    }

    /// <summary>Rolls once for this click and updates both charts without changing other choices.</summary>
    private void RollSeed()
    {
        seedText = Number(TownSetupOptions.RandomSeed(int.TryParse(seedText, out var current) ? current : draft.Seed));
        UpdatePreview();
    }

    /// <summary>Validates numeric input and recomputes both views from the same seeded population.</summary>
    private void UpdatePreview()
    {
        if (!int.TryParse(seedText, out var seed) || seed is < 1 or > TownSetupOptions.MaxSeed)
            validation = $"Enter a whole number from 1 to {TownSetupOptions.MaxSeed:N0} for Simulation Seed.";
        else if (!int.TryParse(peopleText, out var people) || people is < 0 or > TownSetupOptions.MaxPeople)
            validation = $"Enter a whole number of neighbors from 0 to {TownSetupOptions.MaxPeople}.";
        else if (!int.TryParse(trafficText, out var traffic) || traffic is < 0 or > TownSetupOptions.MaxTraffic)
            validation = $"Enter a whole number of vehicles from 0 to {TownSetupOptions.MaxTraffic}.";
        else
        {
            validation = null;
            draft = new(seed, people, traffic, social, randomness, profile);
            cachedPreview = null;
        }
    }

    private static string Number(double value, string format = "0.###") => value.ToString(format, CultureInfo.InvariantCulture);
    private static string NameOf(TownTrait value) => value switch
    {
        TownTrait.RiskTolerance => "Risk tolerance",
        TownTrait.Social => "Social need",
        _ => value.ToString()
    };

    private static string EffectOf(TownTrait value) => value switch
    {
        TownTrait.Extraversion => "More outgoing neighbors are more likely to seek company and accept invitations.",
        TownTrait.Agreeableness => "Agreeable neighbors are more likely to socialize and accept a greeting.",
        TownTrait.Openness => "Openness makes reading more appealing.",
        TownTrait.Curiosity => "Curiosity encourages exploring and reading.",
        TownTrait.Patience => "Patient neighbors are more willing to rest or travel farther.",
        TownTrait.Generosity => "Generosity makes helping more likely and slightly increases the appeal of eating.",
        TownTrait.RiskTolerance => "Risk tolerance encourages exploration and affects driving.",
        TownTrait.Hunger => "Hunger makes eating more appealing. Starts between 0.12 and 0.65.",
        TownTrait.Fatigue => "Tired neighbors favor rest. Starts between 0.10 and 0.60.",
        TownTrait.Social => "A stronger need for company encourages socializing. Starts between 0.10 and 0.70.",
        TownTrait.Stimulation => "A need for stimulation encourages reading and exploring. Starts between 0.15 and 0.60.",
        _ => throw new ArgumentOutOfRangeException(nameof(value))
    };
}
