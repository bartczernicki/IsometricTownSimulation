using System.Text.Json;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Intelligence.Memory;

/// <summary>Fills both history buffers for 300 residents, including the maximum sampled evidence.</summary>
public static class DecisionCapacityChecks
{
    public static void Run()
    {
        var world = new IntelligenceWorld(1946, 300, 80, expanded: true);
        var json = IntelligenceJsonContext.Default.WorldMemory;
        var data = JsonSerializer.Deserialize(world.ExportMemory(), json)!;
        data.Elapsed = 600;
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
        foreach (var resident in data.Residents)
        {
            var memory = new MemoryRetention();
            memory.RestoreEntries(resident.Memories);
            var choices = world.EvaluateChoices(resident.Id).ToList();
            var temperature = ActivitySelection.Temperature(data.Randomness);
            var random = new SeededRandom(resident.RandomState);
            resident.Decisions = [];
            for (var i = 0; i < MemoryRetention.DecisionLimit; i++)
            {
                var at = 200 + i * 25;
                var decisionId = 2 * i * data.Capacity + resident.Id + 1;
                var sample = ActivitySelection.Sample(choices, random)!.Value;
                var choice = sample.Choice;
                memory.RememberDecision(at, decisionId, DecisionSource.FreeChoice, temperature, sample, choices,
                    $"Softmax selected {choice.Activity} (utility {choice.Utility:F3}, probability {choice.Probability:0.00%}) after scoring needs, schedule and travel.",
                    null, priority: DecisionPriority.Flexible);
                var completed = $"Completed {choice.Activity} at {choice.AffordanceId} after arrival and timed performance.";
                memory.EndDecision(at + 20, DecisionOutcome.Completed, completed);
                memory.Remember(at + 20, "activity", completed, null, null, .6);

                var id = decisionId + data.Capacity;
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
        var saved = JsonSerializer.Serialize(data, json);
        if (saved.Length > 32_000_000) throw new Exception($"Full decision history exceeds the import limit at {saved.Length:N0} characters");
        world.ImportMemory(saved);
        if (world.ExportMemory() != saved) throw new Exception("A normalized full town changed during the decision history round trip");
        var count = data.Residents.SelectMany(r => world.GetDecisionTraces(r.Id))
            .Where(t => t.Outcome == DecisionOutcome.Completed && t.OtherProbability > 0)
            .Sum(t => t.Candidates.Count(c => c.UtilityBreakdown is not null));
        if (count != 57_600) throw new Exception($"Only {count:N0} of 57,600 scored candidates survived");
        foreach (var resident in data.Residents)
        {
            var history = world.GetDecisionHistory(resident.Id);
            if (history.Count != DecisionHistory.Limit || history.Any(d => d.Priority == null) || history.Where((d, i) =>
                d.DecisionId != data.DecisionSequence - (i + 1) * data.Capacity + resident.Id + 1).Any())
                throw new Exception("Mixed history did not retain the latest decisions in order");
        }
        Console.WriteLine($"PASS · {data.DecisionSequence:N0} decisions and {count:N0} scored candidates round-tripped in {saved.Length:N0} characters");
    }
}
