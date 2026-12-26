using IsometricTownSimulation.Employment;
using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Transportation.Commuting;
using IsometricTownSimulation.Workers;
using System.Text.Json;

namespace IsometricTownSimulation;

internal static class RoutineChecks
{
    static void Require(bool test, string message)
    {
        if (!test) throw new InvalidOperationException(message);
    }

    internal static void Run(int count, string? output)
    {
        Intelligence.IntelligenceWorld.CheckRoutineModel();
        foreach (var seed in Enumerable.Range(1946, count)) Day(seed, seed == 1946 ? output : null);
    }

    static void Day(int seed, string? output)
    {
        var town = TownSimulation.CreateGame(seed);
        town.Configure("speed", 4);
        town.Advance(0);
        var seen = new Dictionary<long, DecisionRecord>();
        var daily = new HashSet<(int Day, int Person, string Rule)>();
        var theaterArrival = false;
        var theaterReturn = false;
        var theater = town.Brain.Site("theater").PlaceId;
        for (var minute = 1; minute <= 1440; minute++)
        {
            town.Advance(.25);
            foreach (var car in town.Cars.Take(town.Traffic))
            {
                var id = car.OwnerId;
                if (town.Homes.Households[id].Commute is not { } trip) continue;
                var answer = town.Brain.Routines(id)[RoutineKind.Work];
                if (answer == "absent")
                    Require(trip.Phase is not (CommutePhase.Outbound or CommutePhase.Working) &&
                        town.Brain.CurrentGoal(id) != $"shift-{id}", "An absent worker was scheduled anyway.");
                if (answer == "late" && trip.Phase == CommutePhase.Outbound)
                    Require(town.ClockHour >= trip.Departure + Intelligence.IntelligenceWorld.LateHours,
                        "Late commuter departed early.");
                if (trip.Phase == CommutePhase.Working && town.Brain.Residents[id].Workplace.Id == theater)
                {
                    var n = town.Resident(id);
                    Require(n.VisitStage == "inside" && n.Node == trip.Workplace, "Employee stuck on the pavement at the Bijou.");
                    theaterArrival = true;
                }
                if (trip.Phase == CommutePhase.Returning && town.Brain.Residents[id].Workplace.Id == theater)
                    theaterReturn = true;
            }
            if (minute % 5 != 0) continue;
            foreach (var person in town.ActiveResidents)
            {
                var history = town.Brain.GetDecisionHistory(person.Id);
                Require(history.Count <= 16 && history.Count(d => d.Outcome == DecisionOutcome.Pending) <= 1,
                    "Too many decisions or overlapping commitments.");
                foreach (var d in history)
                {
                    if (!seen.TryAdd(d.DecisionId, d)) continue;
                    if (d.Selection is { } trace)
                    {
                        var ranges = DecisionMath.DrawRanges(trace);
                        var selected = ranges.Single(r => r.Candidate?.AffordanceId == trace.SelectedAffordanceId);
                        Require(Math.Abs(selected.Start - trace.IntervalStart) < 1e-12 &&
                            Math.Abs(selected.End - trace.IntervalEnd) < 1e-12 && trace.RandomDraw >= trace.IntervalStart &&
                            trace.RandomDraw <= trace.IntervalEnd && Math.Abs(ranges.Sum(r => r.Probability) - 1) < 1e-10,
                            $"Wrong graph interval for decision {trace.DecisionId}.");
                        Require(!d.HasEligibility || town.Brain.GetEligibility(person.Id, d.DecisionId) != null,
                            $"Missing Step 1 evidence for decision {trace.DecisionId}.");
                    }
                    if (d.RoutineDraw is not { } draw) continue;
                    Require(draw.Valid(d), "Unusable graph evidence for " + d.Trigger.Rule);
                    Require(daily.Add((town.Brain.Routines(person.Id).Day, person.Id, d.Trigger.Rule)),
                        $"Repeated {d.Trigger.Rule} for {person.Id} at {minute}");
                    if (d.Trigger.Rule == "Work attendance")
                        Require(!TownStaff.Roster.ContainsKey(person.Id), "Essential attendance randomized.");
                }
            }
            if (minute is 360 or 720 or 1440)
            {
                var report = town.Coverage();
                var json = JsonSerializer.Serialize(report, WorkerJsonContext.Default.DecisionCoverage);
                var workerReport = JsonSerializer.Deserialize(json, WorkerJsonContext.Default.DecisionCoverage)!;
                Require(report.Residents.SequenceEqual(workerReport.Residents), "Worker lost coverage.");
                var totals = report.Residents;
                var zero = totals.Where(r => r.Choices == 0).ToArray();
                Console.WriteLine($"{seed} +{minute} min · {totals.Length} people, {seen.Count} records, " +
                    $"{totals.Count(r => r.FreeDraws + r.Routines == 0)} no draw, {zero.Length} no multi-option draw, " +
                    $"{totals.Count(r => r.RulesOnly)} rules only, {totals.Count(r => r.Total == 0)} no record." +
                    (zero.Length == 0 ? "" : $" No multi-option choice for {string.Join(", ", zero.Take(12).Select(r => r.Id))}"));
                Require(seen.Count == seen.Keys.Max() && seen.Count == totals.Sum(r => r.Total),
                    $"Coverage disagreement at {minute}, max {seen.Keys.Max()}, total {totals.Sum(r => r.Total)}.");
                if (minute == 1440)
                {
                    foreach (var r in totals)
                    {
                        var history = seen.Values.Where(d => d.ResidentId == r.Id).ToArray();
                        Require(history.Length == r.Total && history.Count(d => d.Selection?.CandidateCount > 1) == r.Choices &&
                            history.Count(d => d.RoutineDraw != null) == r.Routines &&
                            history.Count(d => d.ProbabilisticTrace != null) == r.FreeDraws, "Incorrect individual totals.");
                    }
                    Require(zero.Length == 0, "A default resident went all day without a choice.");
                    var save = town.ExportMemory();
                    if (output is not null) File.WriteAllText(output, save);
                    var restored = TownSimulation.CreateGame(seed);
                    restored.ImportMemory(save);
                    var after = restored.Coverage();
                    Require(after.Residents.SequenceEqual(totals), "Reload lost counts or rolled again.");
                    foreach (var r in totals)
                    {
                        var expected = seen.Values.Where(d => d.ResidentId == r.Id).OrderBy(d => d.DecisionId).TakeLast(16);
                        var graph = DecisionTimeline.Build(restored.Brain.GetDecisionHistory(r.Id));
                        Require(graph.Steps.Select(d => d.DecisionId).SequenceEqual(expected.Select(d => d.DecisionId)),
                            "Truncated or reordered graph on reload for " + r.Name);
                        foreach (var d in graph.Steps.Where(d => d.HasEligibility))
                            Require(restored.Brain.GetEligibility(r.Id, d.DecisionId) != null, "Missing archived eligibility.");
                    }
                    Console.WriteLine($"Save {save.Length} chars · {totals.Sum(r => r.Routines)} routine draws · " +
                        $"{totals.Sum(r => r.FreeDraws)} free draws · {totals.Sum(r => r.SingleOption)} single-option");
                }
            }
        }
        if (seed == 1946) Require(theaterArrival && theaterReturn, "No working shift and journey home for the Bijou.");
        foreach (var group in seen.Values.Where(d => d.RoutineDraw != null).GroupBy(d => d.Trigger.Rule))
            Console.WriteLine(group.Key + " · " + string.Join(", ", group.GroupBy(d => d.Activity).Select(g => g.Key + " " + g.Count())));
    }
}
