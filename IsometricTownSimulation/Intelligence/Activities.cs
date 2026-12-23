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

    // The live registry and projected choices use the same availability rules. The railway
    // runs on elapsed time, even when the player holds the town clock at a particular hour.
    private static bool AvailableAt(SemanticAffordance a, double atHour, double elapsed, bool rain, TownEvent? incident) =>
        a.Enabled && ScheduleEntry.InHours(atHour, a.Opens, a.Closes) && (!rain || !NeedsDryWeather(a.Id)) &&
        (a.Id != "platform" || ScheduledTrain.AtPlatform(elapsed)) &&
        (a.EventId is null || incident is { Resolved: false } && (incident.Expires <= 0 || elapsed < incident.Expires));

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

    // A teacher-led outing uses the same equipment and approach paths as
    // independent visits. The school holds each claim until the walk back.
    internal TownLayout.ActivitySlot? ReserveRecess(int id, string activity)
    {
        var m = minds[id];
        var site = byAffordance[activity];
        if (!m.OnDuty || !Eligible(m, site)) return null;
        m.Goal = site;
        Reserve(m, site, double.MaxValue);
        return m.Slot;
    }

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

    // Weather is a manual control. Publish a single bulletin as soon as
    // rain is selected, including when the simulation is paused. A dry
    // choice retires any older rain event before exposing outdoor activities.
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

    private static string SlotActivity(Mind m, SemanticAffordance a, double elapsed, double hunger) => a.Id switch
    {
        "station-wait" => "waiting",
        "hall" => "talking",
        "play" => m.Slot!.Id.StartsWith("sandbox", StringComparison.Ordinal) ? "sandbox" : m.Slot.Id,
        "cafe" => m.Lunch || hunger >= .61 || m.Identity.Id % 3 == 0 ? "eating" : "drinking",
        _ when Carrying(m, elapsed) is "book" or "newspaper" or "schoolbook" => "reading",
        _ when Carrying(m, elapsed) is "shopping-bag" or "bread" => "eating",
        _ when m.Identity.Personality.Openness > .72 => "reading",
        _ => "sitting"
    };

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
