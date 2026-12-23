using IsometricTownSimulation.Intelligence.DecisionMaking;

namespace IsometricTownSimulation;

/// <summary>Replays five ordinary town days. Run explicitly with --decision-days [seed].</summary>
internal static class DecisionDayChecks
{
    internal static void Run(int? singleSeed)
    {
        var all = new List<DecisionRecord>();
        foreach (var seed in singleSeed.HasValue ? new[] { singleSeed.Value } : Enumerable.Range(1946, 5))
        {
            var town = TownSimulation.CreateGame(seed);
            town.Configure("speed", 4);
            var decisions = new Dictionary<long, DecisionRecord>();
            var lastPhase = new Dictionary<long, string>();
            for (var minute = 1; minute <= 1440; minute++)
            {
                town.Advance(.25);
                if (minute % 5 != 0) continue;
                foreach (var person in town.ActiveResidents)
                    foreach (var decision in town.Brain.GetDecisionHistory(person.Id))
                    {
                        decisions[decision.DecisionId] = decision;
                        if (decision.Commitment is { } live)
                            lastPhase[decision.DecisionId] = live.Phase == "Travelling" ? person.State : live.Phase;
                    }
            }
            if (decisions.Count != decisions.Keys.Max())
                throw new InvalidOperationException($"Missing decisions on seed {seed}.");
            Report($"Seed {seed}", decisions.Values);
            Console.WriteLine("Last observation before timeout · " + string.Join(", ",
                decisions.Values.Where(TimedOut).GroupBy(d => lastPhase.GetValueOrDefault(d.DecisionId))
                    .OrderByDescending(g => g.Count()).Select(g => $"{g.Key} {g.Count()}")));
            all.AddRange(decisions.Values);
        }
        Report("Total", all);
        foreach (var group in all.GroupBy(r => r.Priority))
            Report(group.Key?.ToString() ?? "Unknown", group);
        foreach (var group in all.GroupBy(r => r.Activity).OrderByDescending(g => g.Count()).Take(12))
            Report(group.Key, group);
    }

    private static bool TimedOut(DecisionRecord d) => d.OutcomeReason?.Contains("240-second") == true;

    private static void Report(string label, IEnumerable<DecisionRecord> decisions)
    {
        var ended = decisions.Where(d => d.Outcome != DecisionOutcome.Pending).ToArray();
        string Rate(int count) => $"{count} ({count / (double)Math.Max(1, ended.Length):0.00%})";
        string Outcome(DecisionOutcome kind) => Rate(ended.Count(d => d.Outcome == kind));
        var replans = ended.Count(d => d.Outcome == DecisionOutcome.Abandoned &&
            d.OutcomeReason?.Contains("stronger need warrants replanning") == true);
        var timeouts = ended.Count(TimedOut);
        Console.WriteLine($"{label} · {ended.Length} resolved, {decisions.Count() - ended.Length} pending · " +
            $"completed {Outcome(DecisionOutcome.Completed)}, interrupted {Outcome(DecisionOutcome.Interrupted)}, " +
            $"abandoned {Outcome(DecisionOutcome.Abandoned)} (includes {Rate(replans)} replans and {Rate(timeouts)} timeouts)");
    }
}
