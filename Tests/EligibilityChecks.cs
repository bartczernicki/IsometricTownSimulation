using System.Text.Json;
using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Intelligence.Perception;
using IsometricTownSimulation.Transportation;
using IsometricTownSimulation.Workers;

namespace IsometricTownSimulation.Intelligence;

public sealed partial class IntelligenceWorld
{
    internal static void CheckEligibility()
    {
        CheckDistributions();
        CheckWaitAndRetry();
        CheckTravelDraws();
        Console.WriteLine("PASS · recall, travel distribution, hard rules, waiting, time cost and recorded evidence");
    }

    private static void CheckDistributions()
    {
        var option = new EligibilityOption("clock", "Clock", "explore", Mean: 50, Limit: 55, Constraint: TravelLimit.Goal);
        var familiar = option with { Familiarity = .5 };
        IntelligenceChecks.Check(familiar.RecallProbability(.8) == .9, "Four remembered visits raise recall from 80% to 90%");
        var skip = new EligibilitySampler(1946, 0, 1, 0, .2);
        IntelligenceChecks.Check(skip.Check(option) is { Failure: EligibilityFailure.Overlooked, RecallDraw: null, Sample: null } &&
            skip.Check(option with { Nearby = true }) is { Recalled: true, RecallDraw: null, Sample: > 0 } &&
            skip.Check(option with { Protected = true }) is { Passed: true, RecallDraw: null, Sample: null } &&
            skip.Check(option with { Familiarity = 1 }) is { Recalled: true, RecallDraw: null },
            "Certain recall needs no draw, nearby still tests travel, protected activities bypass both");
        const int n = 50000;
        int recalled = 0, moreFamiliar = 0, late = 0;
        double sum = 0, squares = 0;
        for (int i = 1; i <= n; i++)
        {
            var sampler = new EligibilitySampler(1946, 17, i, .8, .2);
            var result = sampler.Check(option);
            if (sampler.Check(familiar).Recalled) moreFamiliar++;
            if (!result.Recalled) continue;
            recalled++;
            if (!result.Passed) late++;
            var time = result.Sample!.Value;
            sum += time;
            squares += time * time;
        }
        var mean = sum / recalled;
        IntelligenceChecks.Check(Math.Abs(recalled / (double)n - .8) < .01 && Math.Abs(moreFamiliar / (double)n - .9) < .01 &&
            Math.Abs(mean - 50) < .25 && Math.Abs(Math.Sqrt(squares / recalled - mean * mean) - 10) < .25 &&
            late > 0 && late < recalled, "Seeded frequencies, mean and standard deviation match the configured model");
        var stable = new EligibilitySampler(1946, 5, 1, 1, .2);
        var before = stable.Check(option);
        _ = stable.Check(option with { Id = "other" });
        IntelligenceChecks.Check(stable.Check(option) == before && before.Sample != stable.Check(option with { Id = "other" }).Sample,
            "One option's draw is independent of evaluation order and distinct from its neighbor's");
        var tiny = new EligibilitySampler(1946, 5, 1, 1, 1e-10);
        IntelligenceChecks.Check(new EligibilityTrace(1, 1e-10, true, [tiny.Check(option)]).Validate(),
            "Small positive variations survive save validation");
        var trace = new EligibilityTrace(1, .2, true, [before]);
        IntelligenceChecks.Check(trace.Validate() && !(trace with { Options = [before with { Sample = before.Sample + 1 }] }).Validate() &&
            !(trace with { Options = [before with { RecallDraw = .1 }] }).Validate(), "Inconsistent recorded draws are rejected");
    }

    private static void CheckWaitAndRetry()
    {
        var world = TraceWorld("clock", "fountain");
        world.Site("clock").Enabled = false;
        world.Configure("baseRecall", 0);
        var m = world.minds[0];
        var state = m.Random.State;
        world.ObserveTrace(1);
        var wait = world.GetDecisionHistory(0).Single();
        IntelligenceChecks.Check(wait is { DecisionType: DecisionType.EligibilityWait, HasEligibility: true, Outcome: DecisionOutcome.Completed,
                ProbabilisticTrace: null, Eligibility.Options: [{ Failure: EligibilityFailure.Unavailable },
                    { Failure: EligibilityFailure.Overlooked }] } && m.Random.State == state && m.Goal is null &&
                m.Choices.Count == 0 && m.NextThink > 1 && world.GetCurrentDecision(0) is null,
            "A failed eligibility attempt records the first blocker for each site, idles and consumes no selection draw");
        var saved = world.ExportMemory();
        var copy = TraceWorld();
        copy.ImportMemory(saved);
        IntelligenceChecks.Check(copy.GetEligibility(0, wait.DecisionId)!.Options.SequenceEqual(wait.Eligibility!.Options),
            "Waiting evidence survives a save and reload");
        world.Configure("baseRecall", 1);
        world.ObserveTrace(1.001);
        IntelligenceChecks.Check(world.decisionSequence == 1, "No instant redraw");
        world.ObserveTrace(m.NextThink + .001);
        IntelligenceChecks.Check(world.GetCurrentDecision(0) is { DecisionId: 2, DestinationId: "fountain" } &&
            world.GetEligibility(0, 1)!.BaseRecall == 0, "Retry at the next normal cycle leaves previous settings intact");
    }

    private static void CheckTravelDraws()
    {
        var town = TownSimulation.CreateGame(1946);
        var due = 600d;
        var world = new IntelligenceWorld(capacity: 1, vehicleCapacity: 0)
        {
            Travel = new TravelTimeEstimator(town),
            NextObligation = (_, _) => ("Work", due)
        };
        var m = world.minds[0];
        m.Memory.Discovered.Clear();
        m.Memory.Discovered.Add("fountain");
        var site = world.Site("fountain");
        var origin = new AgentSample(0, site.X + 45, site.Z, true, false, false, null, "standing");
        var checks = new EligibilityOption[1];
        world.Configure("baseRecall", 1);
        world.Configure("travelVariation", 0);
        var usual = world.ScoreActivities(m, origin)[0];
        IntelligenceChecks.Check(world.ScoreActivities(m, origin, checks)[0] == usual && checks[0] is { Mean: > 25, Sample: null, RecallDraw: null },
            "Certain recall and zero variation give the original baseline score");
        var mean = checks[0].Mean!.Value;
        var reserve = world.Travel.Estimate(0, Distance(site.X, site.Z, m.Identity.Workplace.X, m.Identity.Workplace.Z), null);
        due = mean - .1 + reserve + TravelTimeEstimator.ArrivalBuffer +
            ActivityDuration.Estimate(site.Duration, m.Identity.Personality.Patience);
        world.Configure("travelVariation", .2);
        IntelligenceChecks.Check(world.ScoreActivities(m, origin, checks).IsEmpty && checks[0] is
            { Constraint: TravelLimit.Obligation, Failure: EligibilityFailure.Infeasible, NormalDraw: null, Sample: null },
            "Trips that usually miss an obligation are rejected before any travel draw");
        due += .2;
        for (var i = 0; i < 100; i++)
        {
            world.decisionSequence = i;
            if (world.ScoreActivities(m, origin, checks).IsEmpty) break;
        }
        IntelligenceChecks.Check(checks[0] is { Failure: EligibilityFailure.TooLate } && checks[0].Sample > checks[0].Limit,
            "A slower estimate can eliminate the only activity without scoring it");
        var tightDeadline = due;
        var delayed = checks[0].Sample;
        due = 600;
        var accepted = world.ScoreActivities(m, origin, checks)[0];
        var sample = checks[0].Sample!.Value;
        IntelligenceChecks.Check(sample == delayed && sample > mean && Math.Abs(accepted.Breakdown.TravelCost - usual.Breakdown.TravelCost + .03 * (sample - mean)) < 1e-12 &&
            accepted.Breakdown.TravelCost < usual.Breakdown.TravelCost,
            "The sampled time replaces typical travel in the existing discretionary cost");
        town.Configure("dayCycle", false);
        IntelligenceChecks.Check(Math.Abs(world.ScoreActivities(m, origin, checks)[0].Breakdown.TravelCost -
            usual.Breakdown.TravelCost - .03 * (mean - 25)) < 1e-12 &&
            checks[0] is { Constraint: TravelLimit.Goal, Sample: > 0 }, "A held clock keeps the elapsed goal limit only");
        town.Configure("dayCycle", true);
        due = tightDeadline;
        IntelligenceChecks.Check(!world.TryChoose(m, origin, false) &&
            world.GetDecisionHistory(0).Single().DecisionType == DecisionType.EligibilityWait,
            "An all-late result causes a wait");
        due = 600;

        var bookshop = world.Site("books");
        IntelligenceChecks.Check(!world.TravelBudget(m, bookshop, 45, 18.95).Fits &&
            world.TravelBudget(m, bookshop, 45, 18.95).Constraint == TravelLimit.Closing,
            "A trip must leave enough time to finish the activity before closing");
        IntelligenceChecks.Check(world.ScoreActivities(m, origin with { X = site.X + 500 }, checks).IsEmpty &&
            checks[0] is { Constraint: TravelLimit.Goal, Failure: EligibilityFailure.Infeasible, Sample: null },
            "Very long trips fail the elapsed goal limit before sampling");
        world.Configure("baseRecall", 0);
        IntelligenceChecks.Check(world.ScoreActivities(m, origin with { X = site.X + 18 }, checks).Length == 1 && checks[0].Nearby &&
            world.ScoreActivities(m, origin with { X = site.X + 18.01 }, checks).IsEmpty && !checks[0].Nearby,
            "Nearby uses the same 18-unit boundary as perception");
        m.Memory.Discovered.Add("diner");
        m.Needs = m.Needs with { Hunger = .9 };
        checks = new EligibilityOption[2];
        IntelligenceChecks.Check(world.ScoreActivities(m, origin, checks).Length == 1 &&
            checks[0] is { Id: "diner", Protected: true, RecallDraw: null, Sample: null, Passed: true },
            "An essential meal remains available even at zero baseline recall");

        world.Configure("baseRecall", 1);
        IntelligenceChecks.Check(world.TryChoose(m, origin, false), "Real selection after a travel draw");
        var record = world.GetDecisionHistory(0).Single(d => d.ProbabilisticTrace is not null);
        var trace = record.Eligibility!;
        var snapshot = world.ExportMemory();
        _ = world.InspectGraph(0);
        _ = world.EvaluateChoices(0);
        var graph = JsonSerializer.Serialize(world.InspectGraph(0), WorkerJsonContext.Default.InspectorReport);
        var payload = JsonSerializer.Serialize(trace, WorkerJsonContext.Default.EligibilityTrace);
        IntelligenceChecks.Check(graph.Contains("hasEligibility") && !graph.Contains("normalDraw") && trace.Validate() &&
            JsonSerializer.Deserialize(payload, WorkerJsonContext.Default.EligibilityTrace)!.Options.SequenceEqual(trace.Options) &&
            world.ExportMemory() == snapshot, "Graph refresh stays compact and inspection never changes the stream or evidence");
        world.ImportMemory(snapshot);
        IntelligenceChecks.Check(world.GetEligibility(0, record.DecisionId)!.Options.SequenceEqual(trace.Options),
            "All hard rules, draws and sampled times survive save and load");
    }
}
