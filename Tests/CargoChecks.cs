using System.Text.Json.Nodes;
using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Transportation;

namespace IsometricTownSimulation.Intelligence;

public sealed partial class IntelligenceWorld
{
    internal static void CheckCargo()
    {
        CheckCargoDraws();
        CheckCargoResponders();
        CheckCargoTravel();
        CheckCargoForecast();
        CheckCargoScope();
        Console.WriteLine("PASS · cargo frequency, volunteer priority, travel deadlines, forecasts and saved calls");
    }

    private static void CheckCargoDraws()
    {
        var world = new IntelligenceWorld(capacity: 1, vehicleCapacity: 0, expanded: true);
        world.hour = 12;
        var site = world.Site("clock");
        foreach (var boundary in new[] { .38, .52, .66 })
        foreach (var hazard in new[] { Math.BitDecrement(boundary), boundary, Math.BitIncrement(boundary) })
        {
            world.StartRandomEvent(site, hazard);
            var e = world.Events.SingleOrDefault();
            RequireDecision(hazard switch
            {
                < .38 => e?.Title == "Neighbors stop to catch up",
                < .52 => e?.IsFallenCargo == true,
                < .66 => e is null,
                _ => e?.Title == "Neighbors swap stories"
            }, $"Wrong branch at event boundary {hazard}");
            if (e != null) world.RetireEvent(e);
        }

        // At fixed time with no vehicles a failed breakdown proposes a gathering.
        // Compare each real event with the original three draws, including empty starts.
        foreach (var start in new[] { 12, 22 })
        {
            world.hour = start;
            for (ulong seed = 0; seed < 256; seed++)
            {
                var draws = new SeededRandom(seed);
                if (draws.Next() >= RandomEventChance(60, 1)) continue;
                draws.Next();
                var hazard = draws.Next();
                world.random.State = seed;
                world.UpdateEvents(60, 0);
                var incident = world.Events.SingleOrDefault();
                RequireDecision(world.random.State == draws.State && (start == 22 ? incident is null : hazard switch
                {
                    < .38 => incident?.Kind == "gathering",
                    < .52 => incident is { IsFallenCargo: true, Kind: "emergency", TargetId: null, Expires: 180 },
                    < .66 => incident is null,
                    _ => incident?.Kind == "gathering"
                }), $"Unexpected cargo event or random state at {start}h and hazard {hazard}");
                if (incident != null) world.RetireEvent(incident);
            }
        }
    }

    private static IntelligenceWorld CargoWorld(TravelTimeEstimator? travel = null)
    {
        var world = new IntelligenceWorld(capacity: 7, vehicleCapacity: 0, expanded: true) { Travel = travel };
        world.Configure("eventFrequency", 0);
        foreach (var m in world.minds)
        {
            m.NextThink = 1000;
            m.HasTools = false;
        }
        world.ObserveCargo(0);
        return world;
    }

    private void ObserveCargo(double time, double atHour = 12, double x = 5, double z = 4, bool inside = false) =>
        Step(0, time, atHour, "clear", minds.Length,
            new[] { 0, 1, 5, 6 }.Select(id => new AgentObservation(id, x, z, true, false, inside, null, "standing")).ToArray(), []);

    private string WitnessCargo(double x = 5, double z = 4)
    {
        var e = CreateEvent("emergency", "Fallen cargo", x, z, 180, null, isFallenCargo: true);
        foreach (var m in minds) knowledge.Witness(m.Memory, e, now);
        return "respond-" + e.Id;
    }

    private static void CheckCargoResponders()
    {
        var w = CargoWorld();
        var site = w.WitnessCargo();
        bool Offered(int id) => w.EvaluateChoices(id).Any(c => c.AffordanceId == site);
        bool Respond(int id) => w.TryEmergency(w.minds[id], w.ObservationOf(id)!.Value);
        RequireDecision(w.RequestActivity(1, "clock"), "A volunteer has an existing errand");
        var previous = w.GetCurrentDecision(1)!.DecisionId;
        w.minds[0].HasTools = true;
        w.minds[5].HasTools = true;
        RequireDecision(!Offered(0) && Offered(5) && Respond(5), "Only equipped adults can respond immediately");
        w.minds[6].HasTools = true;
        RequireDecision(!Offered(6) && !Respond(6), "An equipped lead does not need a backup");
        w.NotifyInterrupted(5, "Called away.");
        w.minds[5].NextThink = 1000;
        w.ObserveCargo(3.99);
        RequireDecision(!Offered(1) && !Respond(1) && w.GetCurrentDecision(1)?.DecisionId == previous,
            "Both paths leave the original errand intact during the first four minutes");
        w.ObserveCargo(4);
        RequireDecision(Offered(1) && Respond(1) && w.minds[1].Plan[0].AffordanceId == "hardware" &&
            w.GetCurrentDecision(1) is { DecisionType: DecisionType.EmergencyOverride } call &&
            call.InterruptedDecisionId == previous, "An unequipped lead can now collect supplies");
        w.minds[6].HasTools = false;
        RequireDecision(!Offered(6) && !Respond(6) && Offered(5) && Respond(5),
            "Only an equipped backup can join the lead still collecting tools");
        var saved = w.ExportMemory();
        w.ImportMemory(saved);
        w.minds[6].HasTools = true;
        RequireDecision(w.Events.Single().IsFallenCargo && !Offered(6), "Saved goals count before slots are renewed");
        w.ObserveCargo(5);
        RequireDecision(w.Site(site).Reservations.Count == 2 && Offered(1) && Offered(5),
            "Both existing volunteers retain their claims after fresh observations");
        var response = w.Site(site);
        w.ObserveCargo(6, x: response.X, z: response.Z);
        w.ObserveCargo(7, x: response.X, z: response.Z);
        var finish = w.minds[5].PerformUntil;
        RequireDecision(finish > 7 && !w.Events.Single().Resolved, "Arrival alone cannot resolve the call");
        w.ObserveCargo(finish, x: response.X, z: response.Z);
        w.ObserveCargo(finish + .1, x: response.X, z: response.Z);
        RequireDecision(w.Events.Single() is { Resolved: true } done && done.Resolution.StartsWith("Assistance completed") &&
            response.Reservations.Count == 0 && w.minds[1].Goal != response && w.minds[5].Goal != response &&
            w.GetDecisionHistory(5).Count(d => d.Activity == "assist" && d.Outcome == DecisionOutcome.Completed) == 1 &&
            !w.GetDecisionHistory(1).Any(d => d.Activity == "assist" && d.Outcome == DecisionOutcome.Completed),
            "The equipped backup completes one job and releases both claims");
    }

    private static void CheckCargoTravel()
    {
        var town = TownSimulation.CreateGame(1946);
        var travel = new TravelTimeEstimator(town);
        var w = CargoWorld(travel);
        var shop = w.Site("hardware");
        var site = w.WitnessCargo(shop.X + 8, shop.Z);
        bool Offered() => w.EvaluateChoices(1).Any(c => c.AffordanceId == site);
        var pickup = travel.Estimate(1, 10, null) + 4;
        var finish = pickup + travel.Estimate(1, 8, null) + 16 + 5;
        void At(double elapsed, double beforeClosing) =>
            w.ObserveCargo(elapsed, shop.Closes - beforeClosing * TownSimulation.TownHoursPerSecond, shop.X - 10, shop.Z);
        At(5, pickup + .1);
        RequireDecision(Offered(), "Only travel to the shop and pickup need to fit before closing");
        At(5, pickup - .1);
        RequireDecision(!Offered(), "A trip cannot start too late to finish the pickup");
        At(6, -1);
        RequireDecision(!Offered(), "A closed shop cannot provide tools");
        w.minds[1].HasTools = true;
        RequireDecision(Offered(), "An equipped helper does not need an open shop");
        w.minds[1].HasTools = false;
        town.Configure("dayCycle", false);
        At(180 - finish - .1, 1);
        RequireDecision(Offered(), "Holding the clock keeps the shop open");
        At(180 - finish + .1, 1);
        RequireDecision(!Offered(), "Both legs, pickup, work and arrival buffer must still fit before expiry");
        var full = CargoWorld();
        var target = full.WitnessCargo(shop.X, shop.Z);
        full.ObserveCargo(4, 12, shop.X, shop.Z, inside: true);
        var hardware = full.Site("hardware");
        for (var i = 2; i < 2 + hardware.Capacity; i++) hardware.Slots.Add(new(i, 30));
        var lead = full.minds[1];
        var observation = full.ObservationOf(1)!.Value;
        RequireDecision(full.TryEmergency(lead, observation), "A temporarily full shop remains open");
        full.Execute(lead, observation);
        RequireDecision(lead.Goal?.Id == target && !lead.HasTools && lead.Reason.Contains("full"),
            "The volunteer waits for space without claiming tools");
    }

    private static void CheckCargoForecast()
    {
        var w = CargoWorld();
        var site = w.WitnessCargo();
        bool Projected() => w.InspectGraph(1).Forecast!.Candidates.Any(c => c.AffordanceId == site);
        RequireDecision(w.RequestActivity(1, "fountain"), "A witness visits the square");
        // First reach the reserved viewing spot, then start the visit without advancing the forecast clock.
        var spot = w.ReservedSlot(1)!;
        w.ObserveCargo(0, x: spot.X, z: spot.Z);
        w.ObserveCargo(0, x: spot.X, z: spot.Z);
        var m = w.minds[1];
        RequireDecision(m.Stage == "Perform", "Witness reached the reserved spot at the fountain");
        m.PerformUntil = 3;
        RequireDecision(!Projected(), "Projected finish is inside the equipped-only window");
        m.PerformUntil = 4;
        RequireDecision(Projected(), "Forecast uses the projected time at the end of the visit");
        m.PerformUntil = 165;
        RequireDecision(!Projected(), "Forecast excludes a detour that runs past expiry");
        var shop = w.Site("hardware");
        w.ObserveCargo(0, 12, shop.X, shop.Z, inside: true);
        RequireDecision(w.RequestActivity(1, "hardware", true), "A witness is collecting supplies");
        w.ObserveCargo(0, 12, shop.X, shop.Z, inside: true);
        m.PerformUntil = 3;
        var before = w.ExportMemory();
        RequireDecision(Projected() && Projected() && !m.HasTools && w.ExportMemory() == before,
            "Forecast credits future tools without changing live claims, tools or random streams");
    }

    private static void CheckCargoScope()
    {
        var w = CargoWorld();
        foreach (var vehicle in new int?[] { null, 0 })
        {
            var e = w.NotifyEvent("emergency", "A neighbor calls for help with fallen cargo", 5, 4, 180, vehicle);
            w.knowledge.Witness(w.minds[1].Memory, e, w.now);
        }
        var legacy = w.ExportMemory();
        w.ImportMemory(legacy);
        RequireDecision(!legacy.Contains("isFallenCargo") && w.EvaluateChoices(1).Count(c => c.Activity == "assist") == 2,
            "Unmarked manual calls and vehicle emergencies keep the original rules after a v2 reload");
        var invalid = JsonNode.Parse(legacy)!;
        invalid["events"]![1]!["isFallenCargo"] = true;
        try { w.ImportMemory(invalid.ToJsonString()); }
        catch (InvalidDataException)
        {
            RequireDecision(w.Events.All(e => !e.IsFallenCargo), "Invalid cargo metadata cannot modify the town");
            return;
        }
        throw new InvalidOperationException("A vehicle emergency accepted a fallen cargo marker.");
    }
}
