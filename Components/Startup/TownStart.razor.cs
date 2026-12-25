using System.Globalization;
using IsometricTownSimulation.Intelligence;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace IsometricTownSimulation.Components.Startup;

/// <summary>Edits a reproducible draft without creating a simulation, loading memories or advancing time.</summary>
public partial class TownStart
{
    /// <summary>Specifies which population to create and whether to restore a particular history.</summary>
    /// <param name="Options">Resolved settings shared by the preview and both simulation hosts.</param>
    /// <param name="Slot">Separate history identifier, or null for the original numeric seed key.</param>
    /// <param name="Resume">Whether the selected history should be loaded before the first frame.</param>
    public sealed record Launch(TownSetupOptions Options, string? Slot, bool Resume);

    [Parameter, EditorRequired] public EventCallback<Launch> OnStart { get; set; }

    /// <summary>Small browser storage entry used to choose a history before loading resident memories.</summary>
    public sealed class SavedTown
    {
        public int Seed { get; set; }
        public string? Slot { get; set; }
        public double Hour { get; set; }
        public long SavedAt { get; set; }
        public string? OptionsJson { get; set; }
        public string Key => Slot ?? Seed.ToString(CultureInfo.InvariantCulture);
        public string Clock => DateTime.Today.AddHours(Hour).ToString("h:mm tt", CultureInfo.InvariantCulture);
        public string Label => $"Seed {Seed} · {Clock} · " + (Slot is null ? "Original" : "Copy") +
            (SavedAt > 0 ? $" · Saved {DateTimeOffset.FromUnixTimeMilliseconds(SavedAt).LocalDateTime:G}" : "");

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
    private bool editing, loaded;
    private SavedTown[] towns = [];
    private SavedTown? original, selected;
    private string? warning, validation;
    private TownSetupOptions draft = Defaults;
    private TownTrait trait = TownTrait.Extraversion;
    private TownSetupPreview? cachedPreview;
    private TownSetupPreview Preview => cachedPreview ??= TownSetupPreview.Create(draft, trait);
    private string seedText = Number(Defaults.Seed), peopleText = Number(Defaults.People), trafficText = Number(Defaults.Traffic);
    private double social = Defaults.Sociability, randomness = Defaults.Randomness;
    private DistributionProfile profile;

    private SavedTown? MatchingTown => int.TryParse(seedText, out var seed)
        ? selected?.Seed == seed ? selected : towns.FirstOrDefault(t => t.Seed == seed)
        : null;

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

    /// <summary>Reads save summaries once without starting the renderer, workers or autosave.</summary>
    /// <returns>A task that completes when the menu can safely offer launch choices.</returns>
    protected override async Task OnInitializedAsync()
    {
        try
        {
            await using var storage = await JS.InvokeAsync<IJSObjectReference>("import", "./js/town-storage.js");
            towns = await storage.InvokeAsync<SavedTown[]>("listTowns");
            original = towns.FirstOrDefault(t => t.Seed == Defaults.Seed && t.Slot is null);
        }
        catch (JSException)
        {
            warning = "Saved towns are unavailable. You can start a separate town or reload to retry.";
        }
        loaded = true;
    }

    private void OpenSetup() => editing = true;
    private void Back() => editing = false;

    private Task QuickStart() => original is null ? Fresh(Defaults) : Continue(original);
    private Task StartFresh() => validation is null ? Fresh(draft) : Task.CompletedTask;

    /// <summary>Allocates an independent save when the seed is in use or storage could not be checked.</summary>
    /// <param name="options">Unmodified quick-start defaults or the validated draft.</param>
    /// <returns>A task completing after the parent accepts the launch request.</returns>
    private Task Fresh(TownSetupOptions options)
    {
        var separate = warning is not null || towns.Any(t => t.Seed == options.Seed);
        return OnStart.InvokeAsync(new Launch(options, separate ? Guid.NewGuid().ToString("N") : null, false));
    }

    /// <summary>Uses the chosen history's own settings regardless of unsaved form edits.</summary>
    /// <param name="town">The original or separate save selected by the player.</param>
    /// <returns>The launch task, or a completed task if the settings are unreadable.</returns>
    private Task Continue(SavedTown town)
    {
        TownSetupOptions options;
        try { options = town.Options(); }
        catch (Exception ex) when (ex is InvalidDataException or System.Text.Json.JsonException or ArgumentOutOfRangeException)
        {
            warning = "The saved settings could not be opened. The original town is protected.";
            return Task.CompletedTask;
        }
        return OnStart.InvokeAsync(new Launch(options, town.Slot, true));
    }

    /// <summary>Shows the chosen save's seed so the player can resume it or make a fresh draft.</summary>
    /// <param name="e">Selected original seed or separate save identifier.</param>
    private void SelectTown(ChangeEventArgs e)
    {
        selected = towns.First(t => t.Key == e.Value?.ToString());
        seedText = Number(selected.Seed);
        UpdatePreview();
    }

    /// <summary>Rolls once for this click and updates both charts without changing other choices.</summary>
    private void RollSeed()
    {
        seedText = Number(TownSetupOptions.RandomSeed(int.TryParse(seedText, out var current) ? current : draft.Seed));
        ChangeSeed();
    }

    private void ChangeSeed()
    {
        selected = null;
        UpdatePreview();
    }

    /// <summary>Validates numeric input and recomputes both views from the same seeded population.</summary>
    private void UpdatePreview()
    {
        if (!int.TryParse(seedText, out var seed) || seed is < 1 or > TownSetupOptions.MaxSeed)
            validation = $"Enter a whole town seed from 1 to {TownSetupOptions.MaxSeed:N0}.";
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
