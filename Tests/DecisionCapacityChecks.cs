using System.Text.Json;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Intelligence.Memory;

/// <summary>Fills both history buffers for 300 residents, including the maximum sampled evidence.</summary>
public static class DecisionCapacityChecks
{
    public static void Run(string? output = null)
    {
        CheckEvidenceImport();
        var world = new IntelligenceWorld(1946, 300, 80, expanded: true);
        var json = IntelligenceJsonContext.Default.WorldMemory;
        var data = JsonSerializer.Deserialize(world.ExportMemory(), json)!;
        data.Elapsed = 600;
        var catalog = world.Affordances.ToDictionary(site => site.Id);
        var sites = world.Affordances.Where(a => a.ResidentId is null).Select(a => a.Id).ToArray();
        foreach (var resident in data.Residents)
        {
            // Broad discovery and past visits exercise the score terms and omitted probability.
            resident.Discovered = resident.Discovered.Union(sites).ToList();
            foreach (var site in sites.Take(32))
                resident.Memories.Add(new(resident.Memories.Count * 5, "activity", $"Completed a visit at {site}.", null, null, .6));
        }
        world.ImportMemory(JsonSerializer.Serialize(data, json));
        data = JsonSerializer.Deserialize(world.ExportMemory(), json)!;
        var optionCount = 0;
        foreach (var resident in data.Residents)
        {
            var memory = new MemoryRetention();
            memory.RestoreEntries(resident.Memories);
            var choices = world.EvaluateChoices(resident.Id).ToList();
            var temperature = ActivitySelection.Temperature(data.Randomness);
            var random = new SeededRandom(resident.RandomState);
            var eligible = choices.Select(c => c.AffordanceId).ToHashSet();
            // Keep every eligible score for the existing maximum-capacity test. Use distinct
            // full-precision inputs and outcomes in each snapshot so compression can't hide losses.
            EligibilityTrace Snapshot(bool wait)
            {
                var options = resident.Discovered.Select(key =>
                {
                    var site = catalog[key];
                    if (!eligible.Contains(key)) return new EligibilityOption(key, site.Name, site.Activity, EligibilityFailure.Closed);
                    var mean = random.Between(5, 100);
                    if (wait) return new(key, site.Name, site.Activity, EligibilityFailure.Overlooked,
                        RecallDraw: random.Between(.8, 1), Mean: mean, Limit: 240, Constraint: TravelLimit.Goal);
                    var z = random.Between(-2, 2);
                    var sample = EligibilityTrace.TravelSample(mean, EligibilityTrace.Sigma(.2), z);
                    return new(key, site.Name, site.Activity, RecallDraw: random.Between(0, .8),
                        Mean: mean, Limit: 240, Constraint: TravelLimit.Goal, NormalDraw: z, Sample: sample);
                }).ToArray();
                optionCount += options.Length;
                return new(.8, .2, true, options);
            }
            resident.Decisions = [];
            for (var i = 0; i < MemoryRetention.DecisionLimit; i++)
            {
                var at = 200 + i * 25;
                var decisionId = 2 * i * data.Capacity + resident.Id + 1;
                var sample = ActivitySelection.Sample(choices, random)!.Value;
                var choice = sample.Choice;
                memory.RememberDecision(at, decisionId, DecisionSource.FreeChoice, temperature, sample, choices,
                    $"Softmax selected {choice.Activity} (utility {choice.Utility:F3}, probability {choice.Probability:0.00%}) after scoring needs, schedule and travel.",
                    null, priority: DecisionPriority.Flexible, eligibility: Snapshot(false));
                var completed = $"Completed {choice.Activity} at {choice.AffordanceId} after arrival and timed performance.";
                memory.EndDecision(at + 20, DecisionOutcome.Completed, completed);
                memory.Remember(at + 20, "activity", completed, null, null, .6);

                var id = decisionId + data.Capacity;
                if (i % 4 == 3)
                {
                    var lifecycle = new DecisionLifecycle(resident.Id, memory);
                    lifecycle.Wait(at + 20, id, "No known activity came to mind.", Snapshot(true));
                    resident.Decisions.Add(lifecycle.History.Save()!.Single());
                    continue;
                }
                var partner = resident.Id ^ 1;
                var initiator = resident.Id < partner;
                resident.Decisions.Add(i % 2 == 0
                    ? new(id, resident.Id, at + 20, DecisionType.SocialDecision, "Conversation", null, null,
                        new("Mutual acceptance", "Both residents agreed to stop and talk."),
                        SocialEvidence: new(initiator ? id : id - 1, partner, world.Residents[partner].Name, initiator,
                            .634567891234567, .785678912345678, .123456789012345, .213456789012345),
                        Outcome: DecisionOutcome.Completed, OutcomeTime: at + 24, OutcomeReason: "The conversation finished.")
                        { Priority = DecisionPriority.Important }
                    : new(id, resident.Id, at + 20, DecisionType.ScheduledObligation, "Work", choice.AffordanceId, choice.Activity,
                        new("Work shift", "The resident's shift started at the assigned workplace.", 9, 17,
                            Eligibility: "An employee is scheduled to work at this site."),
                        Outcome: DecisionOutcome.Completed, OutcomeTime: at + 24, OutcomeReason: "The scheduled shift ended.")
                        { IsDuty = true, Priority = DecisionPriority.Important });
            }
            resident.Memories = memory.Snapshot();
            resident.RandomState = random.State;
        }
        data.DecisionSequence = 2 * data.Capacity * MemoryRetention.DecisionLimit;
        var saved = MemorySnapshot.Serialize(data);
        if (saved.Length > 32_000_000) throw new Exception($"Full decision history exceeds the import limit at {saved.Length:N0} characters");
        world.ImportMemory(saved);
        if (world.ExportMemory() != saved) throw new Exception("A normalized full town changed during the decision history round trip");
        var packed = JsonSerializer.Deserialize(saved, json)!;
        var firstBlock = packed.PackedResidents![0];
        packed.PackedResidents[0] = firstBlock[..^1];
        Reject(world, JsonSerializer.Serialize(packed, json));
        var count = data.Residents.SelectMany(r => world.GetDecisionTraces(r.Id))
            .Where(t => t.Outcome == DecisionOutcome.Completed && t.OtherProbability > 0)
            .Sum(t => t.Candidates.Count(c => c.UtilityBreakdown is not null));
        if (count != 57_600) throw new Exception($"Only {count:N0} of 57,600 scored candidates survived");
        foreach (var resident in data.Residents)
        {
            void CheckEvidence(long id, EligibilityTrace expected)
            {
                if (world.GetEligibility(resident.Id, id) is not { } actual ||
                    actual with { Options = expected.Options } != expected || !actual.Options.SequenceEqual(expected.Options))
                    throw new Exception($"Eligibility evidence changed on decision {id}.");
            }
            foreach (var entry in resident.Memories)
                if (entry.Decision?.Evidence is { } e) CheckEvidence(e.DecisionId, e.Eligibility!);
            foreach (var record in resident.Decisions!)
                if (record.DecisionType == DecisionType.EligibilityWait) CheckEvidence(record.DecisionId, record.Eligibility!);
            var history = world.GetDecisionHistory(resident.Id);
            if (history.Count != DecisionHistory.Limit || history.Any(d => d.Priority == null) || history.Where((d, i) =>
                d.DecisionId != data.DecisionSequence - (i + 1) * data.Capacity + resident.Id + 1).Any())
                throw new Exception("Mixed history did not retain the latest decisions in order");
        }
        if (output is not null) File.WriteAllText(output, saved);
        Console.WriteLine($"PASS · {data.DecisionSequence:N0} decisions, {count:N0} scored candidates and {optionCount:N0} eligibility results round-tripped in {saved.Length:N0} characters");
    }

    private static void CheckEvidenceImport()
    {
        var json = IntelligenceJsonContext.Default.WorldMemory;
        var world = new IntelligenceWorld(capacity: 1, vehicleCapacity: 0);
        var initial = JsonSerializer.Deserialize(world.ExportMemory(), json)!;
        initial.Residents[0].Discovered = ["fountain"];
        initial.EventFrequency = 0;
        string Attempt(double recall)
        {
            initial.BaseRecall = recall;
            world.ImportMemory(JsonSerializer.Serialize(initial, json));
            world.Step(0, 1, 14, "clear", 1, [new(0, 100, 100, true, false, false, null, "standing")], []);
            var before = world.GetEligibility(0, 1) ?? throw new Exception("Live decision had no eligibility evidence.");
            var saved = world.ExportMemory();
            if (!ReferenceEquals(before, world.GetEligibility(0, 1))) throw new Exception("Saving mutated live evidence.");
            world.ImportMemory(saved);
            var restored = world.GetDecisionHistory(0).Single();
            if (restored.Eligibility is not { } trace || !restored.HasEligibility ||
                !before.Options.SequenceEqual(trace.Options) || trace.BaseRecall != recall ||
                (restored.DecisionType == DecisionType.EligibilityWait) != (recall == 0))
                throw new Exception("Live eligibility decision changed during import.");
            return saved;
        }
        var wait = JsonSerializer.Deserialize(Attempt(0), json)!;
        wait.Residents[0].Eligibility = null;
        Reject(world, JsonSerializer.Serialize(wait, json));

        var saved = Attempt(1);
        var data = JsonSerializer.Deserialize(saved, json)!;
        var resident = data.Residents[0];
        var archive = resident.Eligibility!;
        var entry = resident.Memories.Single(m => m.Decision is not null);
        var trace = world.GetEligibility(0, 1)!;
        var option = trace.Options.Single();
        foreach (var corrupt in new byte[][] { [], [255], archive[..^1], [.. archive, 0] })
        {
            resident.Eligibility = corrupt;
            Reject(world, JsonSerializer.Serialize(data, json));
        }
        resident.Eligibility = archive;
        resident.RetainedDecision = entry;
        resident.Memories.Remove(entry);
        world.ImportMemory(JsonSerializer.Serialize(data, json));
        if (world.GetEligibility(0, 1)?.Options.Single() != option)
            throw new Exception("The evicted pending decision lost its evidence.");
        void RejectOptions(params EligibilityOption[] options)
        {
            var sample = entry.Decision!;
            var evidence = sample.Evidence! with { Eligibility = trace with { Options = options } };
            resident.RetainedDecision = entry with { Decision = sample with { Evidence = evidence } };
            Reject(world, MemorySnapshot.Serialize(data));
        }
        RejectOptions(option, option);
        RejectOptions(option with { Id = "missing" });
        RejectOptions(option with { RecallDraw = .25 });
        RejectOptions(option with { Id = "clock" });
        RejectOptions(option, option with { Id = "clock" });
        if (world.GetEligibility(0, 1)?.Options.Single() != option)
            throw new Exception("A rejected save mutated live evidence.");

        resident.Eligibility = null;
        Reject(world, JsonSerializer.Serialize(data, json));
        resident.RetainedDecision = entry with
        {
            Decision = entry.Decision! with { Evidence = entry.Decision.Evidence! with { HasEligibility = false } }
        };
        world.ImportMemory(JsonSerializer.Serialize(data, json));
        if (world.GetDecisionHistory(0).Single() is not { HasEligibility: false, Eligibility: null })
            throw new Exception("A legacy sample acquired fabricated eligibility draws.");
    }

    private static void Reject(IntelligenceWorld world, string json)
    {
        try { world.ImportMemory(json); }
        catch (InvalidDataException) { return; }
        throw new Exception("Corrupt eligibility evidence was accepted.");
    }
}
