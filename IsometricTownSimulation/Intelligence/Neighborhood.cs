using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Intelligence.Perception;
using IsometricTownSimulation.Layouts;

namespace IsometricTownSimulation.Intelligence;

public sealed partial class IntelligenceWorld
{
    /// <summary>
    /// Extends the base catalog with district venues, shared playground activities, garden benches and
    /// apartment shelters.
    /// </summary>
    private void CreateNeighborhood()
    {
        void Site(string id, string name, string activity, int capacity, double duration, double opens,
            double closes, bool indoor, string effects, NeedDelta needs)
        {
            var site = TownLayout.CompactSites.Single(s => s.Id == id);
            AddPublic(id, name, activity, site.X, site.Z, capacity, duration, opens, closes, indoor, effects, needs);
        }

        Site("school", "Kamila Elementary School", "read", 24, 32, 8, 16, true,
            "summer reading and lessons", new(Stimulation: -.6));
        Site("market", "Parker’s Fresh Market", "eat", 12, 16, 6, 21, true,
            "purchase a packed lunch and eat", new(Hunger: -.65));
        Site("library", "Carnegie Reading Room", "read", 12, 28, 8, 20, true,
            "borrow a book", new(Stimulation: -.55));
        Site("cooperative", "Sunrise Farmers’ Cooperative", "eat", 8, 14, 6, 19, true,
            "buy fruit and a fresh sandwich", new(Hunger: -.6));
        Site("hall", "Iza’s Playground", "socialize", 12, 26, 8, 20, false,
            "neighbors meeting by the playground", new(Social: -.5));
        foreach (var game in new[] { "catch", "hopscotch" })
            Add(game, game == "catch" ? "Catch lawn" : "Chalk hopscotch", "hall", "socialize",
                game == "catch" ? PlaygroundLayout.District.CatchX.Average() : 8.35, 73.85, 2, 20, 8, 20, false, null,
                "Two children present in dry weather", "Taking turns together",
                needDeltas: new(Social: -.55, Stimulation: -.5));
        AddPublic("play", "Iza’s Playground equipment", "socialize", 4.4, 71.1, 4, 22, 8, 20, false,
            "children playing together in dry weather", new(Social: -.35, Stimulation: -.5));
        AddPublic("station-wait", "Maplewood Station benches", "rest", -33, -47.5, 4, 38, 0, 24, false,
            "wait on a sheltered bench for the train", new(Fatigue: -.3, Comfort: -.3));
        Site("memorial", "Victory Rose Garden", "explore", 12, 20, 0, 24, false,
            "quiet reflection among the roses", new(Stimulation: -.35, Comfort: -.3));
        foreach (var bench in GardenLayout.North.Benches)
            AddPublic(bench.Id, bench.X < 0 ? "Maple Court garden bench" : "Elm Court garden bench", "rest",
                bench.X, bench.Z + .75 * Math.Cos(bench.Yaw), 2, 24, 6, 21, false,
                "a rest among the flowers", new(Fatigue: -.35, Comfort: -.25));
        foreach (var (id, name) in TownLayout.CourtNames)
            Site(id, name, "shelter", 48, 18, 0, 24, true,
                "a private apartment and porch shelter", new(Safety: -.5));
    }

    /// <summary>
    /// Maps a resident to a stable home. In the expanded town the first four rows fill
    /// cottages and courts, then subsequent rows fill unique units in the courts only.
    /// </summary>
    /// <param name="id">Zero-based resident ID.</param>
    /// <returns>Building and unit indexes for the resident's home.</returns>
    private (int Building, int Unit) AddressOf(int id)
    {
        if (!expanded) return (id % 3, id / 3);
        var building = id % 9;
        var row = id / 9;
        if (row < 4) return (building, row);
        var first = 4 + (row - 4) / 2 * 3;
        return building < 3
            ? (3 + building + row % 2 * 3, first)
            : (building, first + 1 + row % 2);
    }

    /// <summary>
    /// Registers opening hours for venues that require a reserved station.
    /// These venues stay outside the pool of unscheduled errands and ordinary jobs.
    /// </summary>
    private void AddNightVenues()
    {
        void Venue(string id, string name, string activity, int capacity, int opens, int closes)
        {
            var site = TownLayout.CompactSites.Single(s => s.Id == id);
            postedHours.Add(Add(id, name, id, activity, site.X, site.Z, capacity, 60, opens, closes,
                true, null, "A reserved place during opening hours", "A neighborhood visit"));
        }
        Venue("tavern", "Ott’s Bar", "socialize", 12, 17, 2);
        Venue("studio", "Maplewood Dance Studio", "socialize", 6, 14, 15);
        Venue("press", "Maplewood Daily News", "work", 5, 4, 14);
    }

    /// <summary>
    /// Assigns a resident category and draws consistent physical features from a separate appearance stream.
    /// </summary>
    /// <param name="seed">Town seed used to derive the appearance stream.</param>
    /// <param name="id">Stable resident ID used for the stream and category rules.</param>
    /// <param name="role">Assigned role used to identify children and walking residents.</param>
    /// <param name="ownsCar">Whether a walking resident must be excluded from the pupil pool due to car ownership.</param>
    /// <returns>The resident's category, proportions and visual variations.</returns>
    private static ResidentAppearance ComposeAppearance(int seed, int id, string role, bool ownsCar)
    {
        var rng = new SeededRandom(SeededRandom.Derive(seed, id + 500_000));
        // IDs 80–159 are permanently paired with the 80 vehicles. Keep those
        // IDs and their memories stable, and draw pupils from the walking roles.
        var child = role is "newsboy" or "hopscotch" or "chase" ||
            !ownsCar && role == "walker" && id > 12 && (id % 11 == 0 || id < 80 && id % 11 == 2);
        var female = id == 4 || id % 2 == 1;
        return new(child ? "child" : female ? "woman" : "man", rng.Between(child ? .62 : .91, child ? .82 : 1.13),
            rng.Between(.79, 1.27), (int)(rng.Next() * 4), (int)(rng.Next() * 4),
            (int)(rng.Next() * 3), (int)(rng.Next() * 4), (int)(rng.Next() * 5));
    }

    /// <summary>
    /// Looks for a feasible food or rest stop within sight, prioritizing urgent needs before walking
    /// distance.
    /// </summary>
    /// <param name="mind">Resident whose needs and commitments determine whether a detour is allowed.</param>
    /// <param name="observation">Physical state and starting point for the search.</param>
    /// <returns>True if the resident started a nearby meal or rest plan.</returns>
    private bool TryNearbyRelief(Mind mind, AgentSample observation)
    {
        var hunger = mind.Needs.Hunger;
        var fatigue = mind.Needs.Fatigue;
        if (!expanded || hunger < CommitmentPolicy.Hungry && fatigue < CommitmentPolicy.Urgent ||
            observation.Inside || observation.VehicleId is not null || mind.Stage == "Perform" ||
            mind.Goal?.Activity == "assist" || mind.Decisions.Priority == DecisionPriority.Critical) return false;

        var eating = mind.Goal is { } goal && CommitmentPolicy.ProvidesFood(goal.Activity, goal.Id);
        var resting = mind.Goal?.Activity == "rest";
        // When both needs are urgent, stick to the one already being addressed.
        if (eating && hunger >= CommitmentPolicy.Urgent || resting && fatigue >= CommitmentPolicy.Urgent) return false;
        var food = !eating && hunger >= CommitmentPolicy.Hungry && (hunger >= CommitmentPolicy.Urgent || CanYield(mind));
        var rest = !resting && fatigue >= CommitmentPolicy.Urgent;
        if (!food && !rest) return false;

        SemanticAffordance? nearest = null;
        var best = double.MaxValue;
        foreach (var site in publicAffordances)
        {
            var meal = CommitmentPolicy.ProvidesFood(site.Activity, site.Id);
            if (meal ? !food : !rest || site.Activity != "rest") continue;
            var distance = Distance(observation.X, observation.Z, site.X, site.Z);
            if (distance > 18 || !Eligible(mind, site) || !Feasible(mind, site, distance)) continue;
            // Urgent relief wins over an ordinary offer, then prefer the shortest walk.
            var cost = meal && hunger < CommitmentPolicy.Urgent ? distance + 18 : distance;
            if (cost >= best) continue;
            best = cost;
            nearest = site;
        }
        if (nearest is null) return false;
        var trigger = nearest.Activity == "rest"
            ? new DecisionTrigger("Urgent rest", $"Fatigue reached {fatigue:0.00%}. {nearest.Name} was close enough for a rest.",
                Eligibility: "Fatigue was at least 90%.")
            : new DecisionTrigger("Visible food store", $"Hunger reached {hunger:0.00%}. {nearest.Name} was the closest open food stop within sight.",
                Eligibility: hunger >= CommitmentPolicy.Urgent ? "Hunger was urgent at 90% or more." : "Hunger was at least 68%.");
        mind.Memory.Discovered.Add(nearest.Id);
        if (mind.Goal is not null) Interrupt(mind, trigger.Explanation, true);
        return StartGoal(mind, nearest, trigger.Explanation, DecisionType.ReactiveDecision, trigger);
    }

    private string Carrying(Mind m) => Carrying(m, now);

    /// <summary>
    /// Resolves the item being carried, giving a temporary pickup priority over role and gesture defaults.
    /// </summary>
    /// <param name="m">Resident whose role, tools, and current activity determine the fallback item.</param>
    /// <param name="elapsed">Elapsed simulation seconds used to check whether the pickup has expired.</param>
    /// <returns>An item identifier for the renderer, or an empty string for empty hands.</returns>
    private static string Carrying(Mind m, double elapsed)
    {
        if (m.CarryUntil > elapsed) return m.CarriedItem;
        return m.Identity.Role switch
        {
            "newsboy" => "newspaper", "postal" => "mailbag",
            _ when m.Intent.Gesture == "watering" => "watering-can",
            _ when m.Intent.Gesture == "repairing" && m.HasTools => "toolbox",
            _ when m.Identity.Occupation == "Student" => "schoolbook",
            _ => ""
        };
    }
}
