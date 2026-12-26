using System.Text.Json.Nodes;
using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Intelligence.Memory;

namespace IsometricTownSimulation.Intelligence;

public sealed partial class IntelligenceWorld
{
    /// <summary>Exercises sampling boundaries, retained evidence and the actual goal lifecycle.</summary>
    internal static void CheckDecisionTraces()
    {
        List<ChoiceEstimate> choices = [new("a", "read", 0, .25, ""), new("b", "read", 0, .125, ""),
            new("c", "read", 0, .625, "")];
        SampledChoice Draw(double draw) => ActivitySelection.Select(choices, draw);
        IntelligenceChecks.Check(Draw(0).IntervalStart == 0 && Draw(.25).Choice == choices[0] &&
            Draw(Math.BitIncrement(.25)) is { IntervalStart: .25, IntervalEnd: .375 } &&
            Draw(.375).Choice == choices[1] && Draw(Math.BitDecrement(1d)) is { IntervalStart: .375, IntervalEnd: 1 },
            "A shared endpoint belongs to the earlier candidate and the first interval includes zero");
        choices[2] = choices[2] with { Probability = .6249999999999997 };
        IntelligenceChecks.Check(Draw(Math.BitDecrement(1d)).Choice == choices[2], "A rounding remainder still selects the last site");

        // The low-probability winner lies between other alternatives in sampling order.
        // Two omitted candidates precede it and one follows it.
        choices = Enumerable.Range(0, 15).Select(i => new ChoiceEstimate($"s{i:00}", "read", 0,
            (i switch { 0 or 2 or 14 => 2, 4 => 1, _ => 11 }) / 128d, "")).ToList();
        var sample = Draw(26.5 / 128);
        var memory = new MemoryRetention();
        memory.RememberDecision(1, 17, DecisionSource.FreeChoice, .495, sample, choices, "A seat", null);
        var original = memory.Snapshot().Single();
        var decision = original.Decision!;
        IntelligenceChecks.Check(decision.Candidates.Count == 12 && decision.Candidates[^1].AffordanceId == "s04" &&
            decision.Evidence is { CandidateCount: 15, IntervalStart: .203125, IntervalEnd: .2109375, OtherProbability: .046875 } &&
            decision.Candidates.Sum(c => c.Probability) + decision.Evidence.OtherProbability == 1,
            "Retaining a tail winner preserves its original interval and sums the disjoint omitted probabilities");
        memory.Decay(5, 4);
        memory.EndDecision(5, DecisionOutcome.Completed, "Read the book.");
        var completed = memory.Snapshot().Single();
        IntelligenceChecks.Check(completed.Salience == original.Salience * Math.Exp(-4d / 600) &&
            completed.Decision!.Evidence is { Outcome: DecisionOutcome.Completed, OutcomeTime: 5 } &&
            decision.Evidence!.Outcome == DecisionOutcome.Pending, "Finalization updates the same episode and preserves earlier snapshots");

        CheckTraceLifecycle();
        CheckTracePersistence();
    }

    private static IntelligenceWorld TraceWorld(params string[] sites)
    {
        var world = new IntelligenceWorld(capacity: 1, vehicleCapacity: 0);
        world.Configure("eventFrequency", 0);
        world.Configure("sociability", 0);
        var discovered = world.minds[0].Memory.Discovered;
        discovered.Clear();
        discovered.UnionWith(sites);
        return world;
    }

    private void ObserveTrace(double time, double x = 100, double z = 100) =>
        Step(0, time, 14, "clear", 1, [new(0, x, z, true, false, false, null, "standing")], []);

    private static void CheckTraceLifecycle()
    {
        var world = TraceWorld("fountain");
        var mind = world.minds[0];
        var rng = new SeededRandom(mind.Random.State);
        world.ObserveTrace(1);
        var first = world.GetDecisionTraces(0).Single();
        IntelligenceChecks.Check(first is { DecisionId: 1, SimulationTime: 1, DecisionSource: DecisionSource.FreeChoice,
                CandidateCount: 1, IntervalStart: 0, IntervalEnd: 1, OtherProbability: 0, Temperature: .495 } &&
            first.RandomDraw == rng.Next() && mind.Random.State == rng.State && first.SelectedCandidate.Distance > 100,
            "The episode records the actual single draw, time, temperature and distance");
        world.Configure("randomness", 2);
        world.EvaluateChoices(0);
        var row = world.Inspect(0).Sections.SelectMany(s => s.Rows).Single(r => r.Trace is not null);
        IntelligenceChecks.Check(row.Trace!.Temperature == .495 && row.Trace.SelectedCandidate == first.SelectedCandidate &&
            world.Inspect(0, false).Sections.Count == 0 && world.GetDecisionTraces(0).Count == 1 && mind.Random.State == rng.State,
            "A later evaluation or inspection never resamples or replaces historical evidence");

        mind.Memory.Discovered.Clear();
        mind.Memory.Discovered.Add("clock");
        mind.CommitmentUntil = 2;
        world.ObserveTrace(2);
        var history = world.GetDecisionTraces(0);
        IntelligenceChecks.Check(history is [{ DecisionSource: DecisionSource.Replanning, DecisionId: 2, Outcome: DecisionOutcome.Pending },
                { DecisionId: 1, Outcome: DecisionOutcome.Abandoned, OutcomeTime: 2 }] &&
            history[0].Temperature == 1.62 && first.Outcome == DecisionOutcome.Pending,
            "Replanning abandons the previous ID and records a new draw at the current temperature");
        IntelligenceChecks.Check(world.RequestActivity(0, "clock", urgent: true), "A host can replace the selected goal with the same site");
        world.NotifyInterrupted(0, "Test host intervention.");
        IntelligenceChecks.Check(world.GetDecisionTraces(0) is [{ Outcome: DecisionOutcome.Interrupted, OutcomeTime: 2 },
            { Outcome: DecisionOutcome.Abandoned }], "Same-site host requests close the old trace exactly once without adding a draw");

        var timeout = TraceWorld("fountain");
        timeout.ObserveTrace(1);
        timeout.minds[0].NextThink = 300;
        timeout.ObserveTrace(242);
        IntelligenceChecks.Check(timeout.GetDecisionTraces(0).Single().Outcome == DecisionOutcome.Abandoned, "A timed-out trip is abandoned");
        var failed = TraceWorld("fountain");
        var actor = failed.minds[0];
        actor.Choices = failed.EvaluateChoices(0).ToList();
        var draw = ActivitySelection.Sample(actor.Choices, actor.Random)!.Value;
        failed.byAffordance["fountain"].Available = false;
        failed.StartDecision(actor, draw, .495, DecisionSource.FreeChoice);
        IntelligenceChecks.Check(failed.GetDecisionTraces(0).Single() is { Outcome: DecisionOutcome.Abandoned, OutcomeTime: 0 } &&
            actor.Goal is null, "A failed start retains the actual draw as abandoned");
        var empty = TraceWorld();
        empty.ObserveTrace(1);
        IntelligenceChecks.Check(empty.GetDecisionTraces(0).Count == 0 && empty.decisionSequence == 0, "An empty evaluation consumes no decision ID");

        var dormant = TraceWorld("fountain");
        dormant.ObserveTrace(1);
        dormant.Step(0, 2, 14, "clear", 0, [], []);
        IntelligenceChecks.Check(dormant.GetDecisionTraces(0).Single() is { Outcome: DecisionOutcome.Interrupted, OutcomeTime: 2 },
            "Deactivation closes the pending trace even when no interruption episode is needed");
        var retired = TraceWorld();
        retired.NotifyEvent("rain", "An afternoon shower", 1, 1);
        retired.ObserveTrace(1);
        var weatherGoal = retired.GetDecisionTraces(0).Single();
        retired.ImportMemory(retired.ExportMemory());
        IntelligenceChecks.Check(weatherGoal.Outcome == DecisionOutcome.Pending && retired.CurrentGoal(0) is null &&
            retired.GetDecisionTraces(0).Single() is { Outcome: DecisionOutcome.Abandoned, OutcomeTime: 1 },
            "Retiring an old shower during reload closes its response without erasing the draw");
    }

    private static void CheckTracePersistence()
    {
        var world = TraceWorld("fountain");
        world.ObserveTrace(1);
        world.minds[0].NextThink = 200;
        var saved = world.ExportMemory();
        var restored = TraceWorld();
        restored.ImportMemory(saved);
        var pending = restored.GetDecisionTraces(0).Single();
        IntelligenceChecks.Check(pending.SelectedCandidate == world.GetDecisionTraces(0).Single().SelectedCandidate &&
            pending.Outcome == DecisionOutcome.Pending, "Reload preserves the original pending draw");
        restored.ObserveTrace(2, 5, 4);
        restored.ObserveTrace(3, 5, 4);
        restored.ObserveTrace(190, 5, 4);
        IntelligenceChecks.Check(restored.GetDecisionTraces(0).Single() is { DecisionId: 1, Outcome: DecisionOutcome.Completed, OutcomeTime: 190 },
            "The resumed activity completes the original decision");
        restored.ObserveTrace(201);
        IntelligenceChecks.Check(restored.GetDecisionTraces(0)[0].DecisionId == 2, "A new draw after reload receives the next ID");

        var stable = restored.ExportMemory();
        void RejectTrace(Action<JsonObject> change)
        {
            var payload = JsonNode.Parse(saved)!;
            var decision = payload["residents"]![0]!["memories"]![0]!["decision"]!.AsObject();
            change(decision);
            try { restored.ImportMemory(payload.ToJsonString()); }
            catch (InvalidDataException)
            {
                IntelligenceChecks.Check(restored.ExportMemory() == stable, "Invalid trace rejected atomically");
                return;
            }
            throw new InvalidOperationException("Corrupted decision evidence was accepted.");
        }
        RejectTrace(d => d["evidence"]!.AsObject().Remove("randomDraw"));
        RejectTrace(d => d["evidence"]!["randomDraw"] = 1);
        RejectTrace(d => d["evidence"]!["intervalEnd"] = .5);
        RejectTrace(d => d["evidence"]!["otherProbability"] = .3);
        RejectTrace(d => d["evidence"]!["outcome"] = 3);
        RejectTrace(d => d["evidence"]!["decisionId"] = 42);
        RejectTrace(d => d["evidence"]!["temperature"] = 0);
        RejectTrace(d => d["evidence"]!["candidateCount"] = 99);
        RejectTrace(d => d["candidates"]![0]!["utilityBreakdown"]!["hunger"] = 100);

        var legacy = JsonNode.Parse(saved)!.AsObject();
        legacy.Remove("decisionSequence");
        var summary = legacy["residents"]![0]!["memories"]![0]!["decision"]!.AsObject();
        summary.Remove("evidence");
        var winner = summary["candidates"]![0]!.AsObject();
        winner.Remove("distance");
        winner.Remove("utilityBreakdown");
        restored.ImportMemory(legacy.ToJsonString());
        var rows = restored.Inspect(0).Sections.Single(s => s.Title == InspectorSection.RememberedDecisions).Rows;
        IntelligenceChecks.Check(restored.GetDecisionTraces(0).Count == 0 && rows.Single().Trace is null && rows[0].Value.Contains("Softmax"),
            "Legacy histories retain their summary without inventing a draw or scores");
    }
}
