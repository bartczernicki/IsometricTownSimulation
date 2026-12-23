using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Intelligence.Memory;
using IsometricTownSimulation.Intelligence.Motivation;

/// <summary>Checks candidate scores before softmax, sampling or goal execution.</summary>
internal static class ActivityEvaluationChecks
{
    internal static void Run()
    {
        var traits = new Personality(.5, .5, .5, .5, .5, .5, .5, .5, .5, .5, .5);
        var needs = new NeedState(.4, .5, .6, .7, .2);
        var memory = new MemoryRetention();
        var bench = new SemanticAffordance { Id = "bench-1", Name = "Bench", PlaceId = "square", Activity = "rest" };
        memory.Discovered.Add(bench.Id);
        memory.Remember(1, "activity", "Completed rest at bench-1.", null, null, .5);
        memory.Remember(2, "interruption", "Left bench-1.", null, null, .5);
        List<ScheduleEntry> schedule = [new(22, 6, "rest", .25), new(2, 4, "rest", .5), new(1, 6, "eat", 1)];

        ChoiceEstimate Score(double hour, bool rain = false, bool expanded = false, bool carrying = false) =>
            new ActivityEvaluation(traits, needs, schedule, memory, hour, 1, rain, expanded, elapsed: 0, carrying: carrying)
                .Estimate(bench, 40, .3);

        double Expected(double importance) =>
            DecisionPolicy.Utility(traits, needs.ToRecord(), "rest", 40, .3, importance, false, 1 / 8d);
        IntelligenceChecks.Check(Score(2).Utility == Expected(.75) && Score(4).Utility == Expected(.25) && Score(6).Utility == Expected(0),
            "Matching schedule weights add across midnight and exclude the closing hour");
        IntelligenceChecks.Check(Score(2).Probability == 0 && Score(2).Reason.EndsWith("learned True", StringComparison.Ordinal),
            "Scoring explains discovery and leaves probability assignment to selection");
        IntelligenceChecks.Check(Score(2, expanded: true).Utility == Expected(.75) + (.65 - 8 * .075) &&
            Score(2, expanded: true, carrying: true).Utility == Expected(.75) + 3.5,
            "A carried item changes the value of a distant bench in the expanded town");
        IntelligenceChecks.Check(Score(2, rain: true, expanded: true).Utility == Expected(.75) - .8 * (1 + traits.Neuroticism),
            "Rain removes the bench bonus and penalizes outdoor destinations");
        IntelligenceChecks.Check(memory.Entries.Count == 2 && memory.Familiarity(bench.Id) == .125,
            "Repeated evaluation leaves history intact and counts only completed activities");

        var seats = new SemanticAffordance { Id = "station-wait", Name = "Benches", PlaceId = "station", Activity = "rest" };
        var platform = new SemanticAffordance { Id = "platform", Name = "Platform", PlaceId = "station", Activity = "explore" };
        double At(SemanticAffordance site, double elapsed, double distance) =>
            new ActivityEvaluation(traits, needs, schedule, memory, 14, 1, false, true, elapsed, false)
                .Estimate(site, distance, 0).Utility;
        IntelligenceChecks.Check(At(seats, 117, 10) > At(seats, 116.99, 10) &&
            At(seats, 117, 40) == At(seats, 116.99, 40) && At(seats, 162, 10) < At(seats, 117, 10),
            "Only nearby benches gain the extra waiting bonus in the 45 seconds before arrival");
        IntelligenceChecks.Check(At(platform, 42, 6) > At(platform, 62, 6) &&
            At(platform, 42, 6) > At(platform, 42, 35) && At(platform, 42, 6) == At(platform, 162, 6),
            "The value of meeting the train depends on walking time and the time before departure");
    }
}
