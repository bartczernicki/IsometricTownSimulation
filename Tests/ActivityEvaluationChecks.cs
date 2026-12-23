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
                .Estimate(bench, 40, .3).WithProbability(0);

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
        var rest = Score(2, expanded: true).UtilityBreakdown!.Value;
        IntelligenceChecks.Check(Close(rest.Fatigue, 1.7) && Close(rest.Comfort, .14) && Close(rest.Personality, .1) &&
            Close(rest.Schedule, 1.125) && Close(rest.Preference, .195) && Close(rest.Familiarity, .03125) &&
            Close(rest.TravelCost, -1.36) && Close(rest.Destination, .65),
            "Bench contributions include weighted schedule and familiarity, both travel penalties and a separate seat bonus");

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

        UtilityBreakdown Breakdown(string id, string activity, bool rain = false, double distance = 40.125)
        {
            var site = new SemanticAffordance { Id = id, Name = id, PlaceId = id, Activity = activity };
            var candidate = new ActivityEvaluation(traits, needs, schedule, memory, 8, .75, rain, true, 42, false)
                .Estimate(site, distance, -.3);
            var factors = candidate.Breakdown;
            IntelligenceChecks.Check(candidate.Distance == distance && Close(factors.Total, candidate.Utility),
                $"Weighted contributions reconcile with the utility for {id} and retain the original distance");
            return factors;
        }

        var cafe = Breakdown("cafe", "socialize");
        IntelligenceChecks.Check(Close(cafe.Social, 1.26) && Close(cafe.Personality, .825) &&
            Close(cafe.Hunger, .68) && Close(cafe.TravelCost, -1.37175),
            "Sociability scales both parts of social motivation while the café adds hunger and walking cost");
        var shelter = Breakdown("porch", "shelter", rain: true);
        IntelligenceChecks.Check(Close(shelter.Safety, .6) && Close(shelter.Comfort, .4) && Close(shelter.Weather, .8),
            "Weather combines the shelter incentive and the outdoor rain penalty");
        var bed = Breakdown("bed-0", "rest");
        IntelligenceChecks.Check(Breakdown("incident", "assist").Assistance == 1.2 &&
            Close(Breakdown("diner", "eat").Hunger, 1.4) && Close(bed.Fatigue, 2.325) &&
            bed.Destination == -2.4 && Breakdown("platform", "explore", distance: 6).Destination == 2.4,
            "Assistance, food, rest and station timing affect their respective contributions");
        IntelligenceChecks.Check(Close(Breakdown("shift", "work").WorkObligation, .62) &&
            Close(Breakdown("mailbox", "deliver").WorkObligation, .62) &&
            Close(Breakdown("newsstand", "read", distance: 15).Personality, 1.525) &&
            Close(Breakdown("barber", "groom").Stimulation, .7),
            "Work, deliveries, newsstand openness and ordinary errands retain their weighted motivations");
        foreach (var id in new[] { "play", "catch", "hopscotch" })
            IntelligenceChecks.Check(Close(Breakdown(id, "explore").Stimulation, 2.38),
                $"The {id} bonus contributes to the same stimulation factor as exploration");
        Breakdown("station-wait", "rest");
        Breakdown("hall", "explore");
    }

    private static bool Close(double left, double right) => Math.Abs(left - right) < 1e-12;
}
