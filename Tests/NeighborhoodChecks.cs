using System.Text.Json.Nodes;
using IsometricTownSimulation;
using IsometricTownSimulation.Employment;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Layouts;
using IsometricTownSimulation.Snapshots;

public static class NeighborhoodChecks
{
    private static void Check(bool value, string message) { if (!value) throw new InvalidOperationException(message); }

    public static void Run(string? previousMemory = null)
    {
        var town = new TownSimulation(1946, true);
        Check(town.Layout.PlayableArea == 14_382 + 2 * 30 * 23,
            "One new block on each side of the through road");
        Check(town.Layout.StreetCorners == 128 && town.Layout.RoadZ.SequenceEqual(new double[] { -43, -20, 20, 43, 66, 90, 110 }),
            "Seven road rows and two additional outer loops");
        Check(town.Layout.CenterZ == 33.5 && town.Layout.Depth == 179 && TownLayout.NavigableNorth == 115.1,
            "The board and event bounds include the new northern sidewalk");
        town.Configure("people", 300); town.Configure("traffic", 80); town.Configure("eventFrequency", 0.0);
        var initial = town.Advance(0);
        var market = town.Layout.Sites.Single(s => s.Id == "market");
        var school = town.Layout.Sites.Single(s => s.Id == "school");
        var addresses = initial.Apartments!;
        Check(addresses.Length == 300 && addresses.Select(a => a.ResidentId).Distinct().Count() == 300 &&
            addresses.Select(a => (a.PlaceId, a.Unit)).Distinct().Count() == 300, "One window per resident");
        Check(addresses.All(room => town.Neighborhood.Apartment(room.ResidentId) == room),
            "The inspector and renderer agree on every resident's room");
        Check(town.Inspect("person-17")!.Sections.Any(s => s.Title == "Life in the neighborhood") &&
            town.Inspect("person-17", detailed: false)!.Sections.All(s => s.Title != "Life in the neighborhood"),
            "Only detailed resident reports include room details");
        Check(town.Inspect("person-300") is null && town.Inspect("car-80") is null && town.Inspect("person--1") is null,
            "Unknown residents and nonresident vehicles do not get inspection reports");
        for (int i = 0; i < 9; i++)
        {
            var units = addresses.Where(a => a.PlaceId == $"home-{i}").Select(a => a.Unit).Order();
            Check(units.SequenceEqual(Enumerable.Range(0, i < 3 ? 4 : 48)), $"Complete set of rooms in home-{i}");
            if (i < 3) continue;
            var site = town.Layout.Sites.Single(s => s.Id == $"home-{i}");
            Check(site.Width > 5.5 && site.Depth > 10 && site.FacingX * site.X < 0,
                $"Court {i} expands inward from its own avenue");
            var lot = town.Layout.VehicleObstacles.Single(o => o.Id == site.Id);
            Check(town.Layout.VehicleObstacles.All(o => o == lot || o.MinX >= lot.MaxX || o.MaxX <= lot.MinX ||
                o.MinZ >= lot.MaxZ || o.MaxZ <= lot.MinZ), $"No overlapping court or yard at {site.Id}");
        }
        Check(initial.Neighbors.Select(n => n.Appearance!.Category).Distinct().Count() == 3, "Children, women and men are composed");
        Check(initial.Neighbors.Select(n => n.Appearance).Distinct().Count() == 300, "Seeded appearance combinations are diverse");
        var second = new TownSimulation(1946, true).Advance(0);
        Check(initial.Neighbors.Select(n => n.Appearance).SequenceEqual(second.Neighbors.Select(n => n.Appearance)), "Appearance is reproducible");

        var brain = new IntelligenceWorld(1946, 300, 80, true);
        brain.Configure("eventFrequency", 0);
        var playground = brain.Affordances.Single(a => a.Id == "hall");
        var schoolPlace = brain.Affordances.Single(a => a.Id == "school");
        Check(playground.Name == "Iza’s Playground" && !playground.Indoor && playground.Activity == "socialize" &&
            playground.X == 4.4 && playground.Z == 71.1, "The former hall stand remains a reachable outdoor social destination");
        Check(schoolPlace.Name == "Kamila Elementary School" && schoolPlace.Indoor &&
            schoolPlace.X == school.X && schoolPlace.Z == school.Z, "School name changes without moving its indoor doorway");
        Check(brain.Residents.Where(r => r.Id >= 12 && r.Role != "postal" && r.Appearance!.Category != "child")
            .All(r => r.Workplace.Id != "hall"), "Former hall employees have a real indoor workplace");
        var oldWorkplaceSlots = brain.Affordances.Where(a => a.ResidentId is null && a.EventId is null &&
            (a.Indoor || a.Id == "hall") && a.Id is not ("press" or "tavern" or "studio") && !a.Id.StartsWith("home-", StringComparison.Ordinal)).ToArray();
        foreach (var resident in brain.Residents.Where(r => r.Id >= 12 && r.Role != "postal" && r.Appearance!.Category != "child"))
        {
            var oldSlot = oldWorkplaceSlots[resident.Id % oldWorkplaceSlots.Length];
            var expected = resident.Id == TownStaff.Publican ? brain.Site("tavern") :
                resident.Role == "officer" ? brain.Site("police") : oldSlot.Id switch
            {
                "hall" => schoolPlace, "police" => brain.Site("market"), _ => oldSlot
            };
            Check(resident.Workplace.Id == expected.PlaceId && resident.Workplace.X == expected.X && resident.Workplace.Z == expected.Z,
                $"Resident {resident.Id} has the correct workplace after converting the hall and store");
        }
        var visit = new IntelligenceWorld(1946, 1, 0, true);
        visit.Configure("eventFrequency", 0);
        AgentObservation AtPlayground() => new(0, playground.X, playground.Z, true, false, false, null, "standing");
        visit.Step(0, 0, 12, "clear", 1, [AtPlayground()], []);
        Check(visit.RequestActivity(0, "hall", true), "The preserved hall ID still admits a playground visit");
        var savedVisit = visit.ExportMemory();
        var reloaded = new IntelligenceWorld(1946, 1, 0, true);
        reloaded.ImportMemory(savedVisit);
        Check(reloaded.ExportMemory().Contains("\"goalId\":\"hall\""), "A saved hall goal reloads as the same site");
        var socialized = false;
        for (var t = 1; t <= 120; t++)
        {
            reloaded.Step(1, t, 12, "clear", 1, [AtPlayground()], []);
            var intent = reloaded.GetIntent(0);
            Check(!intent.Inside, "A playground visit never enters an invisible hall");
            if (intent.AffordanceId == "hall" && intent.ActionProgress == 1) { socialized = true; break; }
        }
        Check(socialized, "A restored playground goal can complete outdoors at its original stand");
        var memory = JsonNode.Parse(brain.ExportMemory())!;
        memory["residents"]![17]!["needs"]!["hunger"] = .95;
        brain.ImportMemory(memory.ToJsonString());
        var agents = brain.Residents.Select(r => new AgentObservation(r.Id, r.Home.X, r.Home.Z, true, false, false, null, "idle")).ToArray();
        agents[17] = agents[17] with { X = market.X, Z = market.Z + 1.2 };
        for (var i = 1; i <= 20; i++) brain.Step(.1, i * .1, 14, "clear", 300, agents, []);
        Check(brain.GetIntent(17).AffordanceId == "market", $"A hungry resident sees and chooses the nearby open food store: {brain.GetIntent(17)}");
        agents[17] = agents[17] with { Z = market.Z, Inside = true };
        for (var i = 1; i < 400; i++) brain.Step(.1, 2 + i * .1, 14, "clear", 300, agents, []);
        Check(brain.GetIntent(17).CarriedItem == "shopping-bag", "Completed real purchase produces a carried shopping bag");
        var purchaseMemory = JsonNode.Parse(brain.ExportMemory())!;
        Check(purchaseMemory["residents"]![17]!["needs"]!["hunger"]!.GetValue<double>() < .55, "Eating actually reduces hunger");
        var restored = new IntelligenceWorld(1946, 300, 80, true); restored.ImportMemory(brain.ExportMemory());
        Check(restored.ExportMemory().Contains("\"carriedItem\":\"shopping-bag\""), "Carried purchase survives atomic memory reload");
        Check(brain.Affordances.Where(a => a.Id.StartsWith("bed-")).Select(a => a.Duration).Distinct().Count() > 100, "Sleep durations vary by resident");

        var crossed = false; var enteredSchool = false; var enteredMarket = false;
        var occupied = false; var sleeping = false; var awake = false; var carried = false; var fullTraffic = false;
        var rooms = new HashSet<(string Place, int Unit)>(); var departures = new HashSet<(string Place, int Unit)>();
        for (var i = 0; i < 12_000; i++)
        {
            var snapshot = town.Advance(.05);
            crossed |= snapshot.Neighbors.Any(n => n.Active && n.Z > 43 && n.State == "crossing");
            enteredSchool |= snapshot.Neighbors.Any(n => n.Inside && n.VehicleId is null && Math.Abs(n.Z - school.Z) < 3 && Math.Abs(n.X - school.X) < 3);
            enteredMarket |= snapshot.Neighbors.Any(n => n.Inside && n.VehicleId is null && Math.Abs(n.Z - market.Z) < 3 && Math.Abs(n.X - market.X) < 3);
            carried |= snapshot.Neighbors.Any(n => n.CarriedItem == "shopping-bag" && !n.Inside);
            foreach (var room in snapshot.Apartments!)
            {
                Check(!room.Lit || room.Occupied && !room.Sleeping, "Apartment lights are truthful occupancy, not time-only animation");
                var key = (room.PlaceId, room.Unit);
                if (room.Occupied) rooms.Add(key); else if (rooms.Contains(key)) departures.Add(key);
                occupied |= room.Occupied; sleeping |= room.Sleeping; awake |= room.Lit;
            }
            if (i % 20 == 0)
            {
                VerifyBounds(snapshot);
                SocietyChecks.VerifyFootprints(snapshot);
                fullTraffic |= snapshot.Cars.Count(c => c.Active) == 80;
            }
        }
        Check(crossed, "Real reserved crossings are used in the new district");
        Check(enteredSchool && enteredMarket, $"Real doorway journeys enter both new school ({enteredSchool}) and market ({enteredMarket})");
        Check(carried, "Purchased items are carried outdoors by actual autonomous residents");
        Check(occupied && sleeping && awake && departures.Count > 0, "Apartment entry, varied sleep, lights and exit happen physically");
        Check(rooms.Select(r => r.Place).Distinct().Count(p => p is not ("home-0" or "home-1" or "home-2")) == 6,
            $"All six retained courts receive visitors. Observed {string.Join(", ", rooms.GroupBy(r => r.Place).Select(g => $"{g.Key}: {g.Count()}"))}");
        Check(fullTraffic, "The extended grid safely supports all 80 vehicles");
        if (previousMemory is not null) CheckPreviousMemory(File.ReadAllText(previousMemory));
        Console.WriteLine($"Extended district passed with area {town.Layout.PlayableArea:F0}, 300 residents, 80 vehicles, {rooms.Count} occupied rooms and {departures.Count} exits.");
    }

    private static void VerifyBounds(Snapshot snapshot)
    {
        Check(snapshot.Neighbors.Count(n => n.Active) == 300, "All 300 residents remain active");
        var northVerge = snapshot.Layout!.RoadZ[^1] + 6.7;
        bool InBounds(double x, double z) =>
            Math.Abs(x) <= 53.7 && z >= -49.7 && z <= northVerge ||
            Math.Abs(x) <= TownLayout.OuterAvenue + 6.7 && z is >= 31.1 and <= 83.9;
        var car = snapshot.Cars.FirstOrDefault(c => c.Active && !InBounds(c.X, c.Z));
        Check(car is null, $"Vehicle outside district bounds at {snapshot.Elapsed:F2}s: {car}");
        var person = snapshot.Neighbors.FirstOrDefault(n => n.Active && !InBounds(n.X, n.Z));
        Check(person is null, $"Resident outside district bounds at {snapshot.Elapsed:F2}s: {person}");
    }

    private static void CheckPreviousMemory(string raw)
    {
        var before = JsonNode.Parse(raw)!;
        var currentEvent = new JsonObject
        {
            ["id"] = "event-" + before["eventSequence"]!.GetValue<int>(), ["kind"] = "emergency",
            ["title"] = "Neighbors at the retained courtyard", ["x"] = -28.05, ["z"] = 74.1,
            ["started"] = before["elapsed"]!.GetValue<double>(), ["expires"] = before["elapsed"]!.GetValue<double>() + 120,
            ["targetId"] = null, ["resolved"] = false, ["resolution"] = ""
        };
        before["eventSequence"] = before["eventSequence"]!.GetValue<int>() + 1;
        before["events"]!.AsArray().Add(currentEvent);
        raw = before.ToJsonString();
        var town = new TownSimulation(before["seed"]!.GetValue<int>(), true);
        town.Configure("people", 300); town.Configure("traffic", 80); town.Configure("eventFrequency", 0);
        town.ImportMemory(raw);
        var after = JsonNode.Parse(town.ExportMemory())!;
        Check(!after["events"]!.AsArray().Single(e => e!["id"]!.GetValue<string>() == currentEvent["id"]!.GetValue<string>())!["resolved"]!.GetValue<bool>(),
            "A current courtyard incident is retained while obsolete northern incidents are archived");
        var retired = before["events"]!.AsArray().Where(e => !e!["resolved"]!.GetValue<bool>() &&
            e["z"]!.GetValue<double>() > TownLayout.NavigableNorth).ToArray();
        var obsoleteGoals = new HashSet<string>();
        foreach (var e in retired)
        {
            var saved = after["events"]!.AsArray().Single(item => JsonNode.DeepEquals(item!["id"], e!["id"]))!;
            Check(saved["resolved"]!.GetValue<bool>() && JsonNode.DeepEquals(saved["z"], e!["z"]), "Outside incidents retain original history but become non-actionable");
            obsoleteGoals.Add("respond-" + saved["id"]!.GetValue<string>());
        }
        var originalResidents = before["residents"]!.AsArray();
        for (var i = 0; i < originalResidents.Count; i++)
        {
            var old = originalResidents[i]!;
            var resident = after["residents"]![i]!;
            foreach (var key in new[] { "memories", "relationships", "information", "discovered", "needs", "carriedItem", "carryUntil" })
                Check(JsonNode.DeepEquals(old[key], resident[key]), $"Resident {i} retains {key}");
            var oldGoal = old["goalId"]?.GetValue<string>();
            Check(oldGoal is not null && obsoleteGoals.Contains(oldGoal) ? resident["goalId"] is null :
                JsonNode.DeepEquals(old["goalId"], resident["goalId"]), $"Resident {i} resumes only a retained destination");
        }
        for (var i = 0; i < 1200; i++)
        {
            var snapshot = town.Advance(.05);
            if (i % 20 == 0) { VerifyBounds(snapshot); SocietyChecks.VerifyFootprints(snapshot); }
        }
        Console.WriteLine($"Previous layout memory migrated: {originalResidents.Count} resident histories; {retired.Length} off-map incidents retained as resolved.");
    }
}
