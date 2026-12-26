using System.Text.Json;
using System.Text.Json.Nodes;
using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Intelligence.Memory;
using IsometricTownSimulation.Workers;

namespace IsometricTownSimulation.Intelligence;

public sealed partial class IntelligenceWorld
{
    private static void CheckRetainedDecisions()
    {
        CheckOverlappingChoices();
        var world = TraceWorld("fountain");
        world.ObserveTrace(1);
        var actor = world.minds[0];
        var original = world.GetCurrentDecision(0)!;
        var trace = original.ProbabilisticTrace!;
        var eligibility = original.Eligibility!;
        var candidates = trace.Candidates.ToList();
        var selection = ActivitySelection.Select(candidates, trace.RandomDraw);
        actor.Decisions.End(world.now, DecisionOutcome.Completed, "Finished.");

        // Mix more than a full window of both mechanisms. Decay between visits leaves
        // some draws only in the archive and some still in behavioral memory.
        for (var i = 2; i <= 36; i++)
        {
            if (i == 31)
            {
                world.now += 2_000;
                actor.Memory.Decay(world.now, 2_000);
            }
            var id = ++world.decisionSequence;
            if (i % 2 == 0)
                actor.Decisions.Begin(world.now, id, DecisionType.AssignedActivity, "Meet", "fountain", "Fountain",
                    new("Social gathering", "Meet the neighbors."), DecisionPriority.Important);
            else
                actor.Decisions.BeginSample(world.now, id, DecisionSource.FreeChoice, trace.Temperature, selection,
                    candidates, "Visit the fountain.", null, DecisionPriority.Flexible, eligibility);
            actor.Decisions.End(world.now, DecisionOutcome.Completed, "Finished.");
        }
        var state = actor.Random.State;
        var saved = world.ExportMemory();
        var resident = JsonNode.Parse(saved)!["residents"]![0]!;
        RequireDecision(resident["archivedDecisions"]!.AsArray().Count == 13 &&
            resident["memories"]!.AsArray().Count == 3 && resident["retainedDecision"] is null,
            "The sixteen sampled choices are saved once across remembered and forgotten episodes");
        world.ImportMemory(saved);
        var history = world.GetDecisionHistory(0);
        RequireDecision(history.Select(d => d.DecisionId).SequenceEqual(Enumerable.Range(21, 16).Reverse().Select(i => (long)i)) &&
            history.All(d => d.Outcome == DecisionOutcome.Completed && d.OutcomeReason == "Finished.") &&
            history.Count(d => d.DecisionType == DecisionType.ProbabilisticChoice) == 8 &&
            world.GetDecisionTraces(0).Count == MemoryRetention.DecisionLimit,
            "Reload preserves the newest sixteen choices across mechanisms in their original order");
        var restored = history[^1].ProbabilisticTrace!;
        RequireDecision(restored.RandomDraw == trace.RandomDraw && restored.Candidates.SequenceEqual(trace.Candidates) &&
            world.GetEligibility(0, 21)!.Options.SequenceEqual(eligibility.Options) && actor.Random.State == state &&
            actor.Memory.Count == 3 && actor.Memory.Familiarity("fountain") == 0,
            "A forgotten decision keeps its original scores, selection and eligibility without teaching the resident");

        var stable = world.ExportMemory();
        void Reject(Action<JsonArray> corrupt)
        {
            var data = JsonNode.Parse(saved)!;
            corrupt(data["residents"]![0]!["archivedDecisions"]!.AsArray());
            try { world.ImportMemory(data.ToJsonString()); }
            catch (InvalidDataException)
            {
                RequireDecision(world.ExportMemory() == stable, "A malformed archive leaves the live town unchanged");
                return;
            }
            throw new InvalidOperationException("A malformed decision archive was accepted.");
        }
        Reject(archive => archive[0] = null);
        Reject(archive => archive.Add(archive[0]!.DeepClone()));
        Reject(archive => archive[0]!["decision"]!["evidence"]!["randomDraw"] = 1);
        Reject(archive => archive[0]!["decision"]!["evidence"]!["decisionSource"] = (int)DecisionSource.Routine);
        Reject(archive => archive[1]!["decision"]!["evidence"]!["decisionId"] = 5);
    }

    private static void CheckOverlappingChoices()
    {
        var world = TraceWorld("fountain");
        world.ObserveTrace(1);
        RequireDecision(world.RequestActivity(0, "clock", true), "A new assignment starts");
        var assignment = world.GetCurrentDecision(0)!;
        var first = world.AtHome(0, true);
        world.AtHome(0, false);
        var json = WorkerJsonContext.Default.InspectorReport;
        var compact = JsonSerializer.Deserialize(JsonSerializer.Serialize(world.InspectGraph(0), json), json)!;
        RequireDecision(compact.DecisionHistory is [{ RoutineDraw.Trace.Candidates.Count: 1 }, { RoutineDraw.Trace.Candidates.Count: 1 }] &&
            world.GetDecisionHistory(0)[0].RoutineDraw!.Trace.Candidates.Count == 3 &&
            compact.CurrentDecision?.DecisionId == assignment.DecisionId && compact.CurrentDecision.Commitment is not null &&
            compact.Forecast?.DecisionId == assignment.DecisionId && world.GetDecisionHistory(0)[2].Commitment is not null,
            "Routine draws keep the older assignment active in both the compact graph and the full report");
        var saved = world.ExportMemory();
        world.ImportMemory(saved);
        RequireDecision(world.AtHome(0, true) == first && world.Routines(0).RoutineDraws == 2 &&
            world.GetDecisionHistory(0).Count == 4, "Reload preserves both the selected routine and its counters");
        world.NotifyInterrupted(0, "Called away.");
        RequireDecision(world.GetDecisionHistory(0) is [{ Outcome: DecisionOutcome.Completed },
            { Outcome: DecisionOutcome.Completed }, { Outcome: DecisionOutcome.Interrupted }, ..],
            "An interruption after reload closes the assignment without overwriting the newer draws");

        world.ImportMemory(saved);
        for (var i = 0; i < DecisionHistory.Limit; i++)
        {
            world.NextRoutineDay();
            world.AtHome(0, true);
        }
        world.ImportMemory(world.ExportMemory());
        var full = world.Inspect(0);
        RequireDecision(full.DecisionHistory!.Count == DecisionHistory.Limit && full.DecisionHistory.All(d => d.RoutineDraw != null) &&
            full.CurrentDecision?.DecisionId == assignment.DecisionId && full.Forecast?.DecisionId == assignment.DecisionId,
            "An active assignment can outlive the full window of routine draws");
        world.NotifyInterrupted(0, "Called away.");
        RequireDecision(world.GetCurrentDecision(0) is null && world.GetDecisionHistory(0).All(d => d.Outcome == DecisionOutcome.Completed),
            "Releasing an older owner leaves the newest sixteen decisions intact");
    }
}
