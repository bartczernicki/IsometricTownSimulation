using System.Text.Json;
using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Transportation;
using IsometricTownSimulation.Workers;

namespace IsometricTownSimulation.Intelligence;

public sealed partial class IntelligenceWorld
{
    /// <summary>Checks a moving forecast against an identical, uninspected resident and the worker wire format.</summary>
    internal static void CheckForecast()
    {
        static IntelligenceWorld WalkToLunch()
        {
            var world = TraceWorld("diner", "bakery", "cafe", "fountain", "clock");
            var site = world.Site("diner");
            var m = world.minds[0];
            m.NextThink = 100;
            m.Needs = m.Needs with { Hunger = .9 };
            world.ObserveTrace(1, site.X + 5, site.Z);
            IntelligenceChecks.Check(world.RequestActivity(0, site.Id), "A hungry resident begins a walk to the diner");
            return world;
        }

        var baseline = WalkToLunch();
        var live = WalkToLunch();
        var mind = live.minds[0];
        var before = live.ExportMemory();
        var state = mind.Random.State;
        var reservation = live.Site("diner").Slots.Single();
        var current = live.EvaluateChoices(0).Single(c => c.AffordanceId == "diner");
        var report = live.Inspect(0);
        var preview = report.Forecast!;
        var ranked = preview.Candidates;
        IntelligenceChecks.Check(preview.DecisionId == report.CurrentDecision!.DecisionId && preview.Explanation.Contains("after eating") &&
            ranked.Single(c => c.AffordanceId == "diner").Probability < current.Probability,
            "The forecast accounts for hunger relief while keeping the original venue eligible");
        IntelligenceChecks.Check(ranked.Count == 5 && ranked.SequenceEqual(ranked.OrderByDescending(c => c.Probability)) &&
            ranked.Take(3).Sum(c => c.Probability) < 1 && Math.Abs(ranked.Sum(c => c.Probability) - 1) < 1e-12,
            "All options contribute to probabilities, including the choices beyond the top three");
        var json = WorkerJsonContext.Default.InspectorReport;
        var copy = JsonSerializer.Deserialize(JsonSerializer.Serialize(report, json), json)!;
        IntelligenceChecks.Check(copy.Forecast!.Candidates.SequenceEqual(ranked) && copy.Forecast.DecisionId == preview.DecisionId,
            "Worker inspection preserves ranked choices and their commitment");
        var compact = live.InspectGraph(0);
        IntelligenceChecks.Check(compact.Forecast!.Candidates.SequenceEqual(ranked) && compact.Forecast.DecisionId == preview.DecisionId &&
            compact.Sections.Count == 0 && live.Inspect(0, false).Forecast is null,
            "The compact graph and expanded inspector agree while a plain summary stays lightweight");
        IntelligenceChecks.Check(live.Inspect(0).Forecast!.Candidates.SequenceEqual(ranked) &&
            live.ExportMemory() == before && state == mind.Random.State && live.Site("diner").Slots.Single() == reservation,
            "Repeated inspection preserves random draws, observations, reservations and retained memories");
        foreach (var world in new[] { baseline, live })
        {
            world.NotifyInterrupted(0, "Time to decide again.");
            world.minds[0].NextThink = 0;
            world.ObserveTrace(2);
        }
        IntelligenceChecks.Check(baseline.GetDecisionTraces(0).Single().RandomDraw == live.GetDecisionTraces(0).Single().RandomDraw &&
            baseline.ExportMemory() == live.ExportMemory(), "Inspection cannot affect the next actual choice");

        CheckForecastTiming();
        Console.WriteLine("PASS · Forecasts project completion, respect both clocks and preserve real choices");
    }

    private static void CheckForecastTiming()
    {
        var town = TownSimulation.CreateGame(1946);
        var world = new IntelligenceWorld(capacity: 1, vehicleCapacity: 0)
        {
            Travel = new TravelTimeEstimator(town),
            NextObligation = (_, _) => ("Work", 600)
        };
        var m = world.minds[0];
        m.NextThink = 100;
        m.Memory.Discovered.UnionWith(["theater", "platform"]);
        var site = world.Site("diner");
        void AtLunch() => world.Step(0, 40, 12.95, "clear", 1,
            [new(0, site.X, site.Z, true, false, true, null, "inside")], []);
        AtLunch();
        IntelligenceChecks.Check(world.RequestActivity(0, "diner"), "The diner is open before the afternoon show");
        AtLunch();
        IntelligenceChecks.Check(m.Stage == "Perform", "The resident arrived and started eating");
        m.PerformUntil = world.Elapsed + 20;
        var now = world.EvaluateChoices(0);
        var next = world.Inspect(0).Forecast!;
        IntelligenceChecks.Check(now.All(c => c.AffordanceId is not ("theater" or "platform")) &&
            next.Candidates.Any(c => c.AffordanceId == "theater") && next.Candidates.Any(c => c.AffordanceId == "platform") &&
            next.Obligation == "Work at 10:57 PM", "Estimated completion allows for a venue opening, a train arrival and later work");
        town.Configure("dayCycle", false);
        var held = world.Inspect(0).Forecast!;
        IntelligenceChecks.Check(held.Candidates.All(c => c.AffordanceId != "theater") && held.Candidates.Any(c => c.AffordanceId == "platform"),
            "The train follows elapsed time when the player holds the town clock");
        m.PerformUntil = world.Elapsed + 30;
        IntelligenceChecks.Check(world.Inspect(0).Forecast!.Candidates.All(c => c.AffordanceId != "platform"),
            "The actual remaining duration moves the estimate past the train departure");
        world.Assign(0, m.Intent, new object(), DecisionType.AssignedActivity, new("Gathering", "Join the neighbors."));
        var unknown = world.Inspect(0).Forecast!;
        IntelligenceChecks.Check(unknown.Candidates.Count == 0 && unknown.Explanation.Length > 0,
            "An assignment with an unknown finish time cannot inherit the previous estimate");
    }
}
