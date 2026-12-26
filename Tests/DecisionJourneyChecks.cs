using System.Text.Json;
using IsometricTownSimulation;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Intelligence.DecisionMaking;
using static IsometricTownSimulation.Intelligence.InspectorRow;

/// <summary>Checks the journey against captured histories and a deterministic live replay.</summary>
internal static class DecisionJourneyChecks
{
    internal static void Run()
    {
        CheckMary();
        CheckArthur();
        CheckLinks();
        CheckBranches();
        CheckLegacyDrawRanges();
        CheckRankedDrawRanges();
        CheckReplay();
        Console.WriteLine("PASS · Mary Harris, Arthur Clark, bounded journeys, chance accounting and read-only replay");
    }

    private static void Check(bool ok, string description)
    {
        if (!ok) throw new InvalidOperationException($"Decision journey failed: {description}");
    }

    private static DecisionRecord[] Fixture(string name, int residentId)
    {
        using var stream = typeof(DecisionJourneyChecks).Assembly.GetManifestResourceStream(
            $"TownChecks.Fixtures.{name.Replace(" ", "")}.json") ?? throw new FileNotFoundException(name);
        using var data = JsonDocument.Parse(stream);
        var root = data.RootElement;
        var history = root.GetProperty("history").Deserialize<DecisionRecord[]>(JsonSerializerOptions.Web)!;
        Check(root.GetProperty("seed").GetInt32() == 1946 && root.GetProperty("name").GetString() == name &&
              root.GetProperty("residentId").GetInt32() == residentId &&
              history.Length == 3 && history.All(r => r.ResidentId == residentId), $"Fixture identity for {name}");
        return history;
    }

    private static void CheckMary()
    {
        var history = Fixture("Mary Harris", 17);
        var journey = DecisionJourney.Build(history, 1214);
        var finished = history[0];
        var nextPlan = finished with { DecisionId = 1301, InterruptedDecisionId = null, Outcome = DecisionOutcome.Pending,
            OutcomeTime = null, SimulationTime = finished.OutcomeTime!.Value + 1 };
        var timeline = DecisionTimeline.Build([nextPlan, ..history]);
        Check(timeline.Steps.Select(d => d.DecisionId).SequenceEqual([1149L, 1214, 1294, 1301]) &&
              timeline.Replacements is [not null, not null, null] &&
              DecisionTimeline.Build([nextPlan]) is { Steps.Count: 1, Replacements.Count: 0 },
              "A completed plan leads to a new choice without fabricating an interruption");
        Check(journey.Steps.Select(d => d.DecisionId).SequenceEqual([1149L, 1214, 1294]) &&
              !journey.EarlierUnavailable, "Mary's exact chain from the middle step");
        foreach (var record in history)
            Check(DecisionJourney.Build(history, record.DecisionId).Steps.SequenceEqual(journey.Steps),
                "Selecting any step yields the same ordered chain");

        var first = journey.Steps[0].ProbabilisticTrace!;
        Check(first.Temperature == .495 && DecisionMath.RandomnessAtDecision(first) == .5,
            "Mary's recorded temperature comes from the default randomness of 0.50");
        foreach (var setting in new[] { 0, .05, .55, 1, 3 })
        {
            var recorded = first with { Temperature = ActivitySelection.Temperature(setting) };
            Check(Math.Abs(DecisionMath.RandomnessAtDecision(recorded) - setting) < 1e-12,
                "Recover the randomness at decision time, including settings beyond the town slider");
        }
        Check(Chance(first.RandomDraw) == "8.51%" && Chance(first.IntervalStart) == "0.28%" &&
              Chance(first.IntervalEnd) == "30.03%" && first.IntervalStart < first.RandomDraw &&
              first.RandomDraw <= first.IntervalEnd, "Diner draw in the original sampling interval");
        Check(journey.Transitions is [var change, var next] && Chance(change.NewChance!.Value) == "1.49%" &&
              Chance(next.NewChance!.Value) == "4.29%" && Math.Round(change.ElapsedSeconds, 1) == 20.9 &&
              Math.Round(next.ElapsedSeconds, 1) == 29.7 &&
              journey.Transitions.All(t => !t.ChosenAgain && t.Reason.Contains("minimum commitment expired") &&
                                           t.Reason.Contains("stronger option")), "Mary's reasons, timing and changed chances");

        CheckDraw(0, "eat", "diner", "29.75%", "market", "57.13%", 4, "13.12%");
        CheckDraw(1, "read", "library", "43.34%", "memorial", "52.33%", 8, "4.33%");
        CheckDraw(2, "socialize", "hall", "91.46%", "library", "4.29%", 11, "4.25%");
        var last = journey.Steps[^1];
        var partial = last.ProbabilisticTrace!;
        Check(partial.CandidateCount == 13 && partial.Candidates.Count == 12 && partial.OtherProbability > 0 &&
              DecisionMath.IllustrativeChance(partial, 3) is null,
            "Mary's #1294 includes the omitted option in the recorded chance but cannot reweight it");
        var ranges = DecisionMath.DrawRanges(partial);
        Check(ranges is [{ Candidate: null, Start: 0 }, { Candidate.AffordanceId: "hall" }, { Candidate: null, End: 1 }] &&
              ranges[0].End == partial.IntervalStart && ranges[1].Start == partial.IntervalStart &&
              ranges[1].End == partial.IntervalEnd && ranges[2].Start == partial.IntervalEnd,
            "Mary's #1294 keeps only the known winning range when a score is missing");
        Check(DecisionMath.IllustrativeChance(first, 0) is { } low && Chance(low) == "6.34%" &&
              DecisionMath.IllustrativeChance(first, .5) is { } original && Chance(original) == "29.75%",
            "The illustration follows Mary's chosen diner even when it was the runner-up");
        Check(last.Outcome == DecisionOutcome.Completed && Math.Round(last.OutcomeTime!.Value - last.SimulationTime, 1) == 65.8 &&
              journey.Steps.Take(2).All(d => d.Outcome == DecisionOutcome.Abandoned), "Only the playground was completed");

        var independent = new DecisionRecord(1300, 17, last.OutcomeTime!.Value, DecisionType.AssignedActivity,
            last.Activity, last.DestinationId, last.Destination, new("Invitation", "Invited back to the playground."));
        Check(DecisionJourney.Build([independent, .. history], 1214).Steps.Count == 3 &&
              DecisionJourney.Build([independent, .. history], 1300).Steps.Count == 1,
            "A later decision at the same place starts a new journey");
        var shorter = DecisionJourney.Build(history[..2], 1294);
        Check(shorter.EarlierUnavailable && shorter.Steps.SequenceEqual(journey.Steps.Skip(1)),
            "A missing first record preserves the two remaining steps");

        void CheckDraw(int index, string action, string chosen, string probability, string rival, string rivalProbability,
            int others, string remainder)
        {
            var draw = journey.Steps[index].ProbabilisticTrace!;
            var branches = DecisionJourney.Branches(draw);
            Check(draw.SelectedAffordanceId == chosen && draw.SelectedCandidate.Activity == action &&
                  Chance(draw.SelectedCandidate.Probability) == probability && branches.Rival?.AffordanceId == rival &&
                  Chance(branches.Rival.Probability) == rivalProbability && branches.OtherCount == others &&
                  Chance(branches.OtherProbability) == remainder, $"Recorded alternatives for #{draw.DecisionId}");
            Check(draw.Candidates.Count(c => c.Probability > draw.SelectedCandidate.Probability) == (index < 2 ? 1 : 0),
                "The first two draws chose the runner-up");
            Check(Math.Abs(draw.SelectedCandidate.Probability + branches.Rival!.Probability + branches.OtherProbability - 1) < 1e-12,
                "Named and grouped alternatives sum to one before rounding");
            var max = DecisionMath.MaxUtility(draw);
            var total = DecisionMath.TotalWeight(draw);
            foreach (var candidate in draw.Candidates)
            {
                var points = DecisionMath.Factors.Sum(f => f.Contribution(candidate.UtilityBreakdown!.Value));
                var weight = DecisionMath.Weight(candidate.Utility, max, draw.Temperature);
                Check(Math.Abs(points - candidate.Utility) < 1e-12 &&
                      Math.Abs(weight / total - candidate.Probability) < 1e-12,
                    $"Displayed factors and weights explain {candidate.AffordanceId} in #{draw.DecisionId}");
            }
        }
    }

    private static void CheckArthur()
    {
        var journey = DecisionJourney.Build(Fixture("Arthur Clark", 168), 454);
        Check(journey.Steps is [{ DecisionId: 326, Outcome: DecisionOutcome.Abandoned, ProbabilisticTrace: not null },
            { DecisionId: 454, Outcome: DecisionOutcome.Interrupted, ProbabilisticTrace: not null },
            { DecisionId: 521, DecisionType: DecisionType.ReactiveDecision, ProbabilisticTrace: null,
                Trigger.Rule: "Visible food store", Outcome: DecisionOutcome.Completed }], "Arthur's two draws and the food rule");
        var diner = journey.Steps[0].ProbabilisticTrace!;
        Check(DecisionMath.IllustrativeChance(diner, 0) is { } low && Chance(low) == "82.96%" &&
              DecisionMath.IllustrativeChance(diner, .5) is { } original && Chance(original) == "46.90%" &&
              DecisionMath.IllustrativeChance(diner, 1) is { } high && Chance(high) == "34.86%",
            "Arthur's #326 shows how higher randomness reduces the strongest option's advantage");
        var trigger = journey.Steps[^1].Trigger;
        Check(trigger.Explanation.Contains("68.35%") && trigger.Eligibility!.Contains("68%") &&
              journey.Transitions[^1].Reason == trigger.Explanation && journey.Transitions[^1].NewChance is null,
            "Arthur saw food and crossed the hunger threshold without a third draw");
    }

    private static void CheckLinks()
    {
        // The first link leads outside the inspector's retained window. The last
        // step is still in progress, even after several updates to its commitment.
        var history = Enumerable.Range(2, 16).Reverse().Select(id =>
            new DecisionRecord(id, 17, id, DecisionType.AssignedActivity, "work", "shift", "Shift",
                new("Assignment", $"Duty {id}"), InterruptedDecisionId: id - 1,
                Outcome: DecisionOutcome.Interrupted, OutcomeTime: id + 1, OutcomeReason: "Reassigned.")).ToArray();
        history[0] = history[0] with { Outcome = DecisionOutcome.Pending, OutcomeTime = null, OutcomeReason = null,
            Commitment = new(DecisionType.ContinuedCommitment, "Travelling", "The shift is still active.", 10) };
        var first = DecisionJourney.Build(history, 9);
        history[0] = history[0] with { Commitment = history[0].Commitment! with { RemainingSeconds = 8 } };
        var updated = DecisionJourney.Build(history, 17);
        Check(first.Steps[^1].Commitment?.RemainingSeconds == 10 && updated.Steps[^1].Commitment?.RemainingSeconds == 8 &&
              updated.Steps[^1].Outcome == DecisionOutcome.Pending && updated.Steps.SequenceEqual(history.Reverse()) &&
              updated.Transitions.Count == 15 && updated.EarlierUnavailable, "Continuing a plan keeps the 16 original steps");
        Check(DecisionJourney.Build(history, 1).Steps.Count == 0, "A missing selection never substitutes another decision");

        var a = history[2] with { InterruptedDecisionId = null };
        var b = history[1];
        var c = history[0];
        Check(DecisionJourney.Build([b, b, a], b.DecisionId).Steps.Count == 0 &&
              DecisionJourney.Build([c, b, b, a], c.DecisionId).Steps.Count == 1 &&
              DecisionJourney.Build([c, b, b, a], a.DecisionId).Steps.Count == 1, "Duplicate IDs break links in either direction");
        var fork = c with { InterruptedDecisionId = a.DecisionId };
        Check(DecisionJourney.Build([fork, b, a], b.DecisionId).Steps.Count == 1 &&
              DecisionJourney.Build([fork, b, a], a.DecisionId).Steps.Count == 1, "Never pick an arbitrary branch at a fork");
        foreach (var invalid in new[] { a with { ResidentId = 19 }, a with { Outcome = DecisionOutcome.Completed },
                     a with { Outcome = DecisionOutcome.Pending }, a with { OutcomeTime = b.SimulationTime + 1 } })
        {
            Check(DecisionJourney.Build([c, b, invalid], invalid.DecisionId).Steps.Count == 1 &&
                  DecisionJourney.Build([c, b, invalid], b.DecisionId).Steps.SequenceEqual([b, c]),
                "Reject another resident, completed or unfinished predecessor, or overlapping timeline");
        }
        var cyclic = a with { InterruptedDecisionId = b.DecisionId };
        Check(DecisionJourney.Build([cyclic, b], b.DecisionId).Steps.SequenceEqual([cyclic, b]),
            "Strict ID ordering rejects a back edge without dropping the valid link");
    }

    private static void CheckBranches()
    {
        var history = Fixture("Mary Harris", 17);
        var original = history[2];
        var draw = original.ProbabilisticTrace!;
        var winner = draw.SelectedCandidate;
        var only = draw with { Candidates = [winner with { Probability = 1 }], CandidateCount = 1, IntervalStart = 0, IntervalEnd = 1 };
        Check(DecisionJourney.Branches(only) is { Rival: null, OtherCount: 0, OtherProbability: 0 },
            "A lone choice has no alternatives");
        Check(DecisionMath.TotalWeight(only) == 1 && DecisionMath.IllustrativeChance(only, 3) == 1,
            "A lone option stays certain at every temperature");
        Check(DecisionMath.DrawRanges(only) is [{ Candidate: not null, Start: 0, End: 1 }],
            "A lone option fills the whole draw scale");
        Check(DecisionMath.Weight(1000, 1000, .12) == 1 && DecisionMath.Weight(920, 1000, .12) is > 0 and < 1e-200,
            "Subtracting the highest score preserves even a tiny weight without overflow");

        // Names can repeat even when IDs and activities differ. Ties retain the recorded order.
        var otherAction = winner with { AffordanceId = "shop", Activity = "shop", Probability = .375 };
        var tie = winner with { AffordanceId = "visit", Activity = "visit", Probability = .375 };
        var tied = draw with { Candidates = [otherAction, tie, winner with { Probability = .125 }],
            CandidateCount = 5, OtherProbability = .125 };
        var branches = DecisionJourney.Branches(tied);
        Check(branches.Rival == otherAction && branches.OtherCount == 3 && branches.OtherProbability == .5 &&
              branches.OtherProbability + branches.Rival.Probability + tied.SelectedCandidate.Probability == 1,
            "A tied rival is named once and the hidden retained option joins both omitted candidates");

        DecisionTransition Reconsider(DecisionTrace replacement)
        {
            var next = history[1] with { ProbabilisticTrace = replacement, Activity = replacement.SelectedCandidate.Activity,
                DestinationId = replacement.SelectedAffordanceId, Destination = replacement.SelectedCandidate.DisplayName };
            return DecisionJourney.Build([next, original], next.DecisionId).Transitions.Single();
        }
        var renamed = history[1].ProbabilisticTrace! with { Candidates = [otherAction, tie, winner with { Probability = .25 }],
            SelectedAffordanceId = "shop", CandidateCount = 3 };
        Check(Reconsider(renamed) is { ChosenAgain: false, NewChance: .25 },
            "The previous plan can be below the strongest rival and share its name");
        Check(Reconsider(renamed with { SelectedAffordanceId = winner.AffordanceId }) is { ChosenAgain: true, NewChance: .25 },
            "Choosing the same plan again keeps both draws");
        Check(Reconsider(renamed with { Candidates = [otherAction, tie], OtherProbability = .25 })
            is { ChosenAgain: false, NewChance: null }, "An omitted plan has no known new chance");
        Check(Reconsider(renamed with { Candidates = [otherAction, tie, winner with { Probability = 0 }],
            CandidateCount = 4, OtherProbability = .25 }).NewChance == 0, "A recorded zero remains distinguishable from missing evidence");
    }

    private static void CheckLegacyDrawRanges()
    {
        // Condense the options after the fountain into one range. The stored table ranks by chance.
        var fountain = new ChoiceEstimate("fountain", "explore", 3.5709, .6173, "");
        var books = new ChoiceEstimate("books", "read", 3.0397, .21106, "");
        var barber = new ChoiceEstimate("barber", "groom", -.121, .00037, "");
        var rest = new ChoiceEstimate("rest", "other", 0, .17127, "");
        var trace = new DecisionTrace(1, 0, 0, DecisionSource.FreeChoice, [fountain, books, rest, barber],
            4, .495, .1041, .00037, .21143, "books", 0, DecisionOutcome.Pending, null, null);
        var ranges = DecisionMath.DrawRanges(trace);
        Check(ranges.Select(r => r.Candidate).SequenceEqual([barber, books, fountain, rest]) &&
              trace.DrawRank is null && trace.SelectedCandidate == books && Chance(books.Probability) == "21.11%" &&
              trace.RandomDraw > ranges[1].Start && trace.RandomDraw <= ranges[1].End &&
              ranges[1].Start == trace.IntervalStart && ranges[1].End == trace.IntervalEnd &&
              Chance(ranges[1].Start) == "0.04%" && Chance(ranges[1].End) == "21.14%" &&
              ranges[2].Start == ranges[1].End && Chance(ranges[2].End - ranges[2].Start) == "61.73%",
            "The old 10.41% draw stays with The Book Nook");
        Check(ActivitySelection.Select([barber, books, fountain, rest], trace.RandomDraw).Choice == fountain,
            "A new 10.41% draw lands in the first 61.73% for Founders’ Fountain");

        var boundary = trace with { Candidates = [books with { Probability = .5 }, fountain with { Probability = .5 }],
            CandidateCount = 2, IntervalStart = 0, IntervalEnd = .5, RandomDraw = .5 };
        Check(DecisionMath.DrawRanges(boundary) is
            [{ Candidate.AffordanceId: "books", Start: 0, End: .5 }, { Candidate.AffordanceId: "fountain", Start: .5, End: 1 }],
            "Tied candidates keep the recorded winner at a shared endpoint");
        Check(DecisionMath.DrawRanges(boundary with { IntervalStart = .5, IntervalEnd = 1, RandomDraw = .75 }) is
            [{ Candidate: null, Start: 0, End: .5 }, { Candidate.AffordanceId: "books", Start: .5, End: 1 }],
            "Conflicting order preserves the recorded range and omits an empty trailing group");
    }

    private static void CheckRankedDrawRanges()
    {
        List<ChoiceEstimate> choices = [
            new("fountain", "explore", 0, .0944, ""), new("theater", "read", 0, .1747, ""),
            new("rest", "other", 0, .0662, ""), new("maple", "rest", 0, .3534, ""),
            new("newsstand", "read", 0, .3113, "")
        ];
        var bijou = ActivitySelection.Select(choices, .7927);
        var corner = ActivitySelection.Select(choices, .50);
        Check(choices.Select(c => c.AffordanceId).SequenceEqual(["maple", "newsstand", "theater", "fountain", "rest"]) &&
              corner is { DrawRank: 2, Choice.AffordanceId: "newsstand" } && Chance(corner.IntervalStart) == "35.34%" &&
              Chance(corner.IntervalEnd) == "66.47%" && bijou is { DrawRank: 3, Choice.AffordanceId: "theater" } &&
              bijou.IntervalStart == corner.IntervalEnd && Chance(bijou.IntervalEnd) == "83.94%",
            "Maple Court comes first, 50% selects Corner Newsstand and 79.27% selects Bijou Theatre");
        var trace = new DecisionTrace(1, 0, 0, DecisionSource.FreeChoice, choices, 5, .495, bijou.RandomDraw,
            bijou.IntervalStart, bijou.IntervalEnd, "theater", 0, DecisionOutcome.Pending, null, null) { DrawRank = bijou.DrawRank };
        var ranges = DecisionMath.DrawRanges(trace);
        Check(ranges.Select(r => r.Candidate).SequenceEqual(choices) && ranges[2].Start == bijou.IntervalStart &&
              ranges[2].End == bijou.IntervalEnd, "The graph and the ranked draw use the same order and bounds");

        List<ChoiceEstimate> tied = [new("b", "rest", 0, .5, ""), new("a", "rest", 0, .5, "")];
        Check(ActivitySelection.Select(tied, .5).Choice.AffordanceId == "a" &&
              ActivitySelection.Select(tied, Math.BitIncrement(.5)).Choice.AffordanceId == "b",
            "Equal chances break ties by ordinal ID and a shared endpoint belongs to the earlier option");

        // 15 options with weights 11 (eleven times), 3, 2, 1, 1 out of 128.
        var top = Enumerable.Range(1, 11).Select(i => new ChoiceEstimate($"p{i:00}", "read", 0, 11d / 128, ""));
        var common = trace with { CandidateCount = 15, Candidates = [..top, new("p12", "read", 0, 3d / 128, "")],
            DrawRank = 1, SelectedAffordanceId = "p01", RandomDraw = .01, IntervalStart = 0, IntervalEnd = 11d / 128,
            OtherProbability = 4d / 128 };
        ranges = DecisionMath.DrawRanges(common);
        Check(ranges.Length == 13 && ranges[^1] is { Candidate: null, Count: 3, End: 1 } && ranges[^1].Start == 124d / 128,
            "An ordinary winner leaves the top twelve followed by a single combined tail");
        var rare = common with { Candidates = [..top, new("p14", "read", 0, 1d / 128, "")],
            DrawRank = 14, SelectedAffordanceId = "p14", RandomDraw = 126.5 / 128, IntervalStart = 126d / 128,
            IntervalEnd = 127d / 128, OtherProbability = 6d / 128 };
        ranges = DecisionMath.DrawRanges(rare);
        Check(ranges.Length == 14 && ranges[11] is { Candidate: null, Count: 2 } && ranges[11].Start == 121d / 128 &&
              ranges[11].End == rare.IntervalStart && ranges[12].Candidate == rare.SelectedCandidate &&
              ranges[12].Start == rare.IntervalStart && ranges[12].End == rare.IntervalEnd &&
              ranges[13] is { Candidate: null, Count: 1, End: 1 } && ranges[13].Start == rare.IntervalEnd,
            "Rank 14 keeps its exact position with ranks 12–13 grouped before it and rank 15 after it");
    }

    private static void CheckReplay()
    {
        var baseline = TownSimulation.CreateGame(1946);
        var inspected = TownSimulation.CreateGame(1946);
        baseline.Configure("speed", 4);
        inspected.Configure("speed", 4);
        var linked = false;
        for (var tick = 0; tick < 96; tick++)
        {
            baseline.Advance(.25);
            inspected.Advance(.25);
            if (tick % 8 != 7) continue;
            // The historical examples need not change their minds on the same schedule
            // in a fresh town. Open a real replacement as soon as one becomes available.
            var people = new List<int> { 17, 168 };
            if (!linked && inspected.ActiveResidents.FirstOrDefault(r =>
                    inspected.Brain.GetDecisionHistory(r.Id).Any(d => d.InterruptedDecisionId != null)) is { } witness)
                people.Add(witness.Id);
            foreach (var id in people.Distinct())
            {
                var history = inspected.Inspect($"person-{id}")!.DecisionHistory!;
                var compact = inspected.Inspect($"person-{id}", detailed: false, graph: true)!;
                Check(compact.DecisionHistory!.Select(Evidence).SequenceEqual(history.Take(2).Select(Evidence)),
                    "Compact and expanded graphs agree about the latest recorded decisions");
                foreach (var record in history)
                {
                    var journey = DecisionJourney.Build(history, record.DecisionId);
                    linked |= journey.Transitions.Count > 0;
                    if (record.ProbabilisticTrace is { } trace)
                    {
                        DecisionJourney.Branches(trace);
                        var ranges = DecisionMath.DrawRanges(trace);
                        var winner = Array.FindIndex(ranges, r => r.Candidate == trace.SelectedCandidate);
                        Check(winner >= 0 && trace.DrawRank == ranges.Take(winner).Sum(r => r.Count) + 1 &&
                              ranges.Sum(r => r.Count) == trace.CandidateCount && ranges[winner].Start == trace.IntervalStart &&
                              ranges[winner].End == trace.IntervalEnd, "Live journeys preserve sampled ranks and intervals");
                        DecisionMath.TotalWeight(trace);
                        DecisionMath.IllustrativeChance(trace, 1);
                    }
                }
            }
        }
        Check(linked, "The inspected run opened a linked journey");
        foreach (var resident in baseline.Brain.Residents)
        {
            var before = baseline.Brain.GetDecisionHistory(resident.Id);
            var after = inspected.Brain.GetDecisionHistory(resident.Id);
            Check(before.Select(Evidence).SequenceEqual(after.Select(Evidence)), "Inspection preserves IDs, choices, draws and outcomes");
        }
        Check(baseline.ExportMemory() == inspected.ExportMemory(), "Opening a journey leaves exported memory byte-identical");
        static (long, string?, double?, int?, DecisionOutcome) Evidence(DecisionRecord d) =>
            (d.DecisionId, d.DestinationId, d.ProbabilisticTrace?.RandomDraw, d.ProbabilisticTrace?.DrawRank, d.Outcome);
    }
}
