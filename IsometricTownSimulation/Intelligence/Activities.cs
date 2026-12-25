using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Layouts;
using IsometricTownSimulation.Venues;
using ScheduledTrain = IsometricTownSimulation.Events.Scheduled.Train;

namespace IsometricTownSimulation.Intelligence;

public sealed partial class IntelligenceWorld
{
    internal TownLayout.ActivitySlot? ReservedSlot(int id) => minds[id].Slot;
    internal TownLayout.ActivitySlot? ActiveSlot(int id) => minds[id].Stage == "Perform" ? minds[id].Slot : null;

    private static bool NeedsDryWeather(string id) =>
        id is "cafe" or "hall" or "play" or "catch" or "hopscotch" or "bench-6" or "bench-7";

    /// <summary>
    /// Checks hours, weather, train presence and incident lifetime for a live or projected destination.
    /// Train arrivals and incident expiry follow elapsed time even when the town clock is held.
    /// </summary>
    /// <param name="a">Site whose availability is being tested.</param>
    /// <param name="atHour">Current or projected town time in fractional hours.</param>
    /// <param name="elapsed">Current or projected elapsed simulation time in seconds.</param>
    /// <param name="rain">Whether rain rules out dry-weather activities.</param>
    /// <param name="incident">Incident linked to this site, if any.</param>
    /// <returns>True if the site is open before resident eligibility and capacity checks.</returns>
    private static bool AvailableAt(SemanticAffordance a, double atHour, double elapsed, bool rain, TownEvent? incident) =>
        a.Enabled && ScheduleEntry.InHours(atHour, a.Opens, a.Closes) && (!rain || !NeedsDryWeather(a.Id)) &&
        (a.Id != "platform" || ScheduledTrain.AtPlatform(elapsed)) &&
        (a.EventId is null || incident is { Resolved: false } && (incident.Expires <= 0 || elapsed < incident.Expires));

    /// <summary>Adjusts the destination's need changes for what the resident actually did there.</summary>
    /// <param name="a">Destination supplying the base changes.</param>
    /// <param name="gesture">Activity selected for the reserved slot, if any.</param>
    /// <param name="intentGesture">Current pose, used to distinguish conversation from quiet sitting.</param>
    /// <returns>Need changes to apply when the activity ends.</returns>
    private static NeedDelta CompletionEffects(SemanticAffordance a, string? gesture, string intentGesture) =>
        gesture switch
        {
            "eating" => a.NeedDeltas with { Hunger = a.Id == "cafe" ? -.6 : -.35 },
            "drinking" => a.NeedDeltas with { Comfort = -.3 },
            "reading" => a.NeedDeltas with { Stimulation = -.4 },
            "sitting" when intentGesture == "talking" => a.NeedDeltas with { Social = -.2 },
            _ => a.NeedDeltas
        };

    private static string ItemReceived(string id) => id switch
    {
        "market" or "cooperative" => "shopping-bag",
        "newsstand" => "newspaper", "bakery" => "bread", "library" or "books" => "book", _ => ""
    };

    internal int? PlayPartner(int id) => minds[id].Playmate;

    /// <summary>
    /// Reserves a pupil's place on the shared playground equipment until the class walks back.
    /// </summary>
    /// <param name="id">Resident ID of the pupil on duty.</param>
    /// <param name="activity">Key of the requested playground activity.</param>
    /// <returns>The assigned slot, or <see langword="null"/> when no place is assigned.</returns>
    internal TownLayout.ActivitySlot? ReserveRecess(int id, string activity)
    {
        var m = minds[id];
        var site = byAffordance[activity];
        if (!m.OnDuty || !Eligible(m, site)) return null;
        m.Goal = site;
        Reserve(m, site, double.MaxValue);
        return m.Slot;
    }

    /// <summary>Marks a pupil as playing and places them at the appropriate point in the activity.</summary>
    /// <param name="id">ID of a pupil with a reserved recess activity.</param>
    /// <param name="progress">Fraction of the activity completed, from zero to one.</param>
    /// <returns>Pose name and world X and Z coordinates for the pupil.</returns>
    internal (string Pose, double X, double Z) RecessPose(int id, double progress)
    {
        var m = minds[id];
        var site = m.Goal!;
        m.Stage = "Perform";
        var (x, z) = Destination(m, site, progress);
        return (site.Id switch
        {
            "play" => SlotActivity(m, site),
            "hall" => "skipping",
            _ => site.Id
        }, x, z);
    }

    internal void EndRecess(int id)
    {
        var m = minds[id];
        if (m.OnDuty && m.Slot != null)
            Interrupt(m, "Putting the playground equipment away.", false, keepDuty: true);
    }

    /// <summary>
    /// Applies a manual weather change and updates the rain bulletin even while the town is paused.
    /// </summary>
    /// <param name="sky">Selected weather. Choosing a value other than <c>rain</c> closes active showers.</param>
    internal void SetWeather(string sky)
    {
        weather = sky;
        if (sky == "rain") AnnounceRain();
        else if (WeatherOverride != null)
            foreach (var e in events)
                if (e is { Kind: "rain", Resolved: false }) Resolve(e, "Weather cleared.");
    }

    private void AnnounceRain()
    {
        if (WeatherOverride == null && EventSummary.Active < 16)
            NotifyEvent("rain", "Rain sends neighbors looking for shelter", 0, 0, 60, -1);
    }

    // Run after everyone has navigated. Neither player earns effects for waiting,
    // and interruption of either reservation ends the shared round this tick.
    private void UpdatePlayRounds()
    {
        UpdateRound(byAffordance["catch"], 20);
        UpdateRound(byAffordance["hopscotch"], 18);
    }

    /// <summary>
    /// Starts paired play when both children arrive, interrupts broken pairings and grants benefits only
    /// after the round finishes.
    /// </summary>
    /// <param name="game">Game whose two reservations identify the players.</param>
    /// <param name="duration">Length of a complete round in simulation seconds.</param>
    private void UpdateRound(SemanticAffordance game, double duration)
    {
        Mind? first = game.Slots.Count > 0 ? minds[game.Slots[0].ResidentId] : null;
        Mind? second = game.Slots.Count > 1 ? minds[game.Slots[1].ResidentId] : null;
        if (first is { Stage: "Ready", Slot: not null } && second is { Stage: "Ready", Slot: not null })
        {
            Begin(first, second);
            Begin(second, first);
        }
        if (first?.Playmate != second?.Identity.Id || second?.Playmate != first?.Identity.Id)
        {
            if (first?.Playmate != null) NotifyInterrupted(first.Identity.Id, "Playmate left the lawn.");
            if (second?.Playmate != null) NotifyInterrupted(second.Identity.Id, "Playmate left the lawn.");
            return;
        }
        if (first is null || second is null) return;
        Tick(first);
        Tick(second);

        void Begin(Mind player, Mind partner)
        {
            player.Stage = "Perform";
            player.Playmate = partner.Identity.Id;
            player.PerformStarted = now;
            player.CommitmentUntil = player.PerformUntil = now + duration;
            player.SlotGesture = game.Id;
        }
        void Tick(Mind player)
        {
            if (now >= player.PerformUntil)
            {
                ApplyEffects(player, game);
                Finish(player);
            }
            else player.Intent = Intent(player, game, false, false, false, null, game.Id);
        }
    }

    private readonly List<SemanticAffordance> postedHours = [];
    private readonly Dictionary<string, int> visitorCounts = new(StringComparer.Ordinal);
    private PlaceHours[]? previousHours;

    /// <summary>
    /// Combines posted hours and weather closures with staff and visitor counts, grouping outdoor activities
    /// under their host venues.
    /// </summary>
    /// <param name="currentHour">Town time in fractional hours.</param>
    /// <param name="currentWeather">Weather selection to combine with active rain incidents.</param>
    /// <param name="activeCount">Number of resident IDs to count, starting at zero.</param>
    /// <returns>One opening status and occupant count for each venue with posted hours.</returns>
    internal PlaceHours[] PlaceSchedule(double currentHour, string currentWeather, int activeCount)
    {
        var localHour = (currentHour % 24 + 24) % 24;
        var rain = currentWeather == "rain" || EventSummary.RainUntil > now;
        visitorCounts.Clear();
        for (var i = 0; i < activeCount; i++)
        {
            var m = minds[i];
            if (m.Intent.AffordanceId is not { } id ||
                (m.OnDuty ? !m.Intent.Inside && !(m.Intent.Activity == "recess" && m.Intent.Gesture.Length > 0) :
                    m.Stage is not ("Perform" or "Acquire"))) continue;
            // Include staff working in the actual building and people using its outdoor amenities.
            var key = id switch
            {
                "play" or "catch" or "hopscotch" => "hall",
                "station-wait" or "platform" => "station",
                _ when m.Goal?.Activity == "work" => m.Goal.PlaceId,
                _ => id
            };
            visitorCounts[key] = visitorCounts.GetValueOrDefault(key) + 1;
        }
        var result = new PlaceHours[postedHours.Count];
        for (var i = 0; i < result.Length; i++)
        {
            var a = postedHours[i];
            var open = a.Enabled && ScheduleEntry.InHours(localHour, a.Opens, a.Closes) && (!rain || !NeedsDryWeather(a.Id));
            var visitors = visitorCounts.GetValueOrDefault(a.Id);
            if (a.Indoor && a.Id != a.PlaceId) visitors += visitorCounts.GetValueOrDefault(a.PlaceId);
            var last = previousHours?[i];
            result[i] = last is not null && last.Open == open && last.Visitors == visitors ? last :
                new(a.Id, a.PlaceId, a.Opens, a.Closes, open, visitors);
        }
        previousHours = result;
        return result;
    }

    // The service dispatcher changes only the mechanic's work stand. The normal physical
    // walking and entrance rules still apply, and an imported memory never restores a pump.
    internal void SetFuelService(double? x, double? z)
    {
        if (!expanded || !byAffordance.TryGetValue("shift-2", out var shift)) return;
        var counter = byAffordance["gas"];
        shift.X = x ?? counter.X;
        shift.Z = z ?? counter.Z;
    }

    /// <summary>
    /// Records a destination claim and, where applicable, assigns a free physical slot without moving other
    /// occupants.
    /// </summary>
    /// <param name="m">Resident whose eligibility has already been checked.</param>
    /// <param name="a">Destination receiving the reservation.</param>
    /// <param name="until">Absolute expiry in elapsed simulation seconds.</param>
    private void Reserve(Mind m, SemanticAffordance a, double until)
    {
        if (expanded && TownLayout.ActivitySlots.TryGetValue(a.Id, out var slots))
        {
            // The registry's existing reservation is the only owner of a physical slot.
            // Never move a neighbor when another reservation ahead of them expires.
            var start = a.Id == "hall" ? 0 : m.Identity.Id % slots.Length;
            for (var i = 0; i < slots.Length; i++)
            {
                var candidate = slots[(start + i) % slots.Length];
                if (a.Slots.Exists(s => minds[s.ResidentId].Slot == candidate)) continue;
                m.Slot = candidate;
                break;
            }
        }
        a.Slots.Add(new(m.Identity.Id, until));
    }

    /// <summary>
    /// Tries nearby benches in a fixed order and extends newspaper possession if a reading trip starts.
    /// </summary>
    /// <param name="m">Resident leaving the newsstand.</param>
    private void FindReadingSeat(Mind m)
    {
        // From the newsstand, try the southwest corner of the square first.
        // A reader still needs a free seat and must reach it on foot.
        ReadOnlySpan<int> seats = [3, 0, 5, 1, 4, 2];
        foreach (int i in seats)
        {
            var bench = byAffordance["bench-" + i];
            if (!StartGoal(m, bench, "Bought the Daily News and found a place to read in the square.",
                DecisionType.ReactiveDecision, new("Newspaper purchase", "The resident found a free bench to read the paper."))) continue;
            m.Memory.Discovered.Add(bench.Id);
            m.CarryUntil = Math.Max(m.CarryUntil, now + 125);
            break;
        }
    }

    private string SlotActivity(Mind m, SemanticAffordance a) => SlotActivity(m, a, now, m.Needs.Hunger);

    /// <summary>
    /// Chooses the activity for a reserved place using the site, carried items and current or projected
    /// hunger.
    /// </summary>
    /// <param name="m">Resident occupying the slot.</param>
    /// <param name="a">Reserved destination.</param>
    /// <param name="elapsed">Current or projected elapsed simulation time in seconds.</param>
    /// <param name="hunger">Hunger level at the start of the activity.</param>
    /// <returns>Gesture used to determine the activity's timing and effects.</returns>
    private static string SlotActivity(Mind m, SemanticAffordance a, double elapsed, double hunger) => a.Id switch
    {
        _ when m.Slot is { Viewing: true } => Gesture(m, a.Activity),
        "station-wait" => "waiting",
        "hall" => "talking",
        "play" => m.Slot!.Id.StartsWith("sandbox", StringComparison.Ordinal) ? "sandbox" : m.Slot.Id,
        "cafe" => m.Lunch || hunger >= .61 || m.Identity.Id % 3 == 0 ? "eating" : "drinking",
        _ when Carrying(m, elapsed) is "book" or "newspaper" or "schoolbook" => "reading",
        _ when Carrying(m, elapsed) is "shopping-bag" or "bread" => "eating",
        _ when m.Identity.Personality.Openness > .72 => "reading",
        _ => "sitting"
    };

    /// <summary>
    /// Chooses the visible action for the current activity, including conversation between residents seated
    /// together.
    /// </summary>
    /// <param name="m">Resident whose assigned gesture may change.</param>
    /// <param name="target">Destination whose other seated participants can join the conversation.</param>
    /// <returns>Gesture for the current performance intent.</returns>
    private string PerformanceGesture(Mind m, SemanticAffordance target)
    {
        if (m.SlotGesture is null) return Gesture(m, target.Activity);
        if (m.SlotGesture == "sitting" && sociability > 0)
        {
            foreach (var slot in target.Slots)
            {
                var other = minds[slot.ResidentId];
                if (other != m && other.Stage == "Perform" && other.SlotGesture == "sitting")
                    return "talking";
            }
        }
        return m.SlotGesture;
    }

    /// <summary>
    /// Explains an outdoor activity only once the resident is performing it at an assigned slot.
    /// </summary>
    /// <param name="m">Resident whose slot, gesture, and carried item determine the description.</param>
    /// <returns>The activity description, or null when no outdoor story applies.</returns>
    private string? OutdoorStory(Mind m) => m.Stage != "Perform" || m.Slot is null ? null : m.Intent.Gesture switch
    {
        "catch" => "Tossing a ball back and forth on the grass.",
        "hopscotch" => "Taking turns on the chalk squares.",
        "reading" when Carrying(m) == "newspaper" => "Reading the Daily News on a park bench.",
        "reading" => "Settled on a park bench with something to read.",
        "eating" when m.Goal?.Id == "cafe" => "Having a meal on the diner patio.",
        "eating" => "Taking a break to eat a packed snack in the park.",
        "drinking" => "Enjoying a drink on the diner patio.",
        "sitting" => "Resting for a while on a park bench.",
        "waiting" => "Waiting for the train on a station bench.",
        "talking" when m.Goal?.Id == "hall" => "Meeting neighbors by the playground.",
        "talking" => "Chatting with the neighbor on the other end of the bench.",
        "slide" => "Climbing the ladder and sliding down.",
        "swing" => "Taking a turn on the playground swing.",
        "sandbox" => "Digging in the sandbox.",
        _ => null
    };

    private static double SlideZ(double progress)
    {
        var climb = Math.Min(1, progress / .55);
        var descent = Math.Clamp((progress - .66) / .28, 0, 1);
        return 73.75 + 1.2 * climb + 1.35 * descent * descent;
    }

    /// <summary>
    /// Resolves a stop to its reserved position, following the slide or hopscotch path during play.
    /// </summary>
    /// <param name="m">Resident whose slot may override the destination center.</param>
    /// <param name="a">Stop in the current plan.</param>
    /// <param name="progress">Fraction of the action completed, from zero to one.</param>
    /// <returns>World X and Z coordinates to use for the resident at this point.</returns>
    private static (double X, double Z) Destination(Mind m, SemanticAffordance a, double progress)
    {
        if (m.Slot is not { } slot || a != m.Goal) return (a.X, a.Z);
        if (slot.Id == "slide") return (slot.X, SlideZ(progress));
        if (a.Id != "hopscotch") return (slot.X, slot.Z);
        // Two turns of sixteen half-second hops, with a beat between turns.
        var beat = Math.Clamp(progress * 36 - (slot.Id == "hopscotch-1" ? 18 : 0), 0, 16);
        var steps = Math.Min(beat, 16 - beat);
        return (slot.X + (7.65 - slot.X) * Math.Min(1, steps), slot.Z + steps * .54);
    }
}
