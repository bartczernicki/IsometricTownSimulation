using IsometricTownSimulation.Layouts;
using IsometricTownSimulation.Venues;

namespace IsometricTownSimulation.Intelligence;

public sealed partial class IntelligenceWorld
{
    internal TownLayout.ActivitySlot? ReservedSlot(int id) => minds[id].Slot;
    internal TownLayout.ActivitySlot? ActiveSlot(int id) => minds[id].Stage == "Perform" ? minds[id].Slot : null;

    private static bool NeedsDryWeather(string id) =>
        id is "cafe" or "hall" or "play" or "catch" or "hopscotch" or "bench-6" or "bench-7";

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
            Interrupt(m, "Putting the playground equipment away.", false);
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
            var open = a.Enabled && InHours(localHour, a.Opens, a.Closes) && (!rain || !NeedsDryWeather(a.Id));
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
            if (!StartGoal(m, bench, "Bought the Daily News and found a place to read in the square.")) continue;
            m.Discovered.Add(bench.Id);
            m.CarryUntil = Math.Max(m.CarryUntil, now + 125);
            break;
        }
    }

    private double ActivityUtility(Mind m, SemanticAffordance a, double distance, bool raining)
    {
        // Don't tie up a seat for a cross-town journey if someone already nearby could use it.
        var walkCost = Math.Max(0, distance - 32) * .075;
        if (a.Id == "newsstand" && distance < 28 && !raining && m.CarryUntil <= now)
            return 1.2 + m.Identity.Personality.Openness;
        if (a.Id is "catch" or "hopscotch")
            return (hour >= 15 || hour < 9 ? 2.05 : .55) + 1.6 * m.Needs.Stimulation +
                (a.Slots.Count > 0 ? 1.5 : 0) - walkCost;
        if (a.Id == "play")
            return (hour >= 15 || hour < 9 ? 2.3 : .8) + 1.6 * m.Needs.Stimulation - walkCost;
        if (a.Id == "station-wait")
            return 1.1 + (distance < 28 ? 1.2 : 0) + (AtPlatform ? 0 : .7) - walkCost;
        if (a.Id == "cafe") return 1.7 * m.Needs.Hunger - walkCost;
        if (a.Id == "hall") return -walkCost;
        if (a.Id.StartsWith("bed-", StringComparison.Ordinal))
            return m.Needs.Fatigue * (distance < 35 ? 1.9 : 1.25) -
                    (hour is >= 5 and < 12 && m.Needs.Fatigue < .7 ? 2.4 : 0);
        if (!raining && a.Id.StartsWith("bench-", StringComparison.Ordinal))
            return m.CarryUntil > now ? 3.5 : .65 - walkCost;
        return 0;
    }

    private string SlotActivity(Mind m, SemanticAffordance a) => a.Id switch
    {
        "station-wait" => "waiting",
        "hall" => "talking",
        "play" => m.Slot!.Id.StartsWith("sandbox", StringComparison.Ordinal) ? "sandbox" : m.Slot.Id,
        "cafe" => m.Lunch || m.Needs.Hunger >= .61 || m.Identity.Id % 3 == 0 ? "eating" : "drinking",
        _ when Carrying(m) is "book" or "newspaper" or "schoolbook" => "reading",
        _ when Carrying(m) is "shopping-bag" or "bread" => "eating",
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
