using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Intelligence.Memory;

/// <summary>Exercises bounded decision history, memory decay and the spread of event information.</summary>
internal static class MemoryChecks
{
    internal static void Run()
    {
        var memory = new MemoryRetention();
        for (var i = 0; i < 65; i++)
            memory.Remember(i, "activity", "Completed reading at library.", null, null, .5);
        IntelligenceChecks.Check(memory.Count == 64 && memory.EpisodeAt(0).At == 1 && memory.Familiarity("library") == 1,
            "History evicts its oldest episode and familiarity saturates after eight visits");

        var choices = Enumerable.Range(1, 13).Select(i => new ChoiceEstimate($"site-{i}", "rest", i, i / 91d, "")).ToList();
        for (var i = 0; i < 17; i++)
        {
            memory.RememberDecision(65 + i, i + 1, DecisionSource.FreeChoice, .495,
                ActivitySelection.Select(choices, .995), choices, "Selected a seat", null);
            memory.EndDecision(65 + i, DecisionOutcome.Completed, "Finished.");
        }
        var decisions = memory.Snapshot().Where(e => e.Decision is not null).ToList();
        IntelligenceChecks.Check(decisions.Count == 16 && decisions[0].At == 66 && memory.Count == 64,
            "The decision limit evicts an old decision before another episode");
        var candidates = decisions[^1].Decision!.Candidates;
        choices.Clear();
        IntelligenceChecks.Check(candidates.Count == 12 && candidates[0].AffordanceId == "site-13" && candidates[^1].AffordanceId == "site-1",
            "A decision keeps a snapshot of its strongest alternatives and low-probability winner");
        memory.Decay(2_000, 1_900);
        IntelligenceChecks.Check(memory.Count == 0 && memory.Familiarity("library") == 0 &&
            memory.SampledDecisions().SequenceEqual(decisions.AsEnumerable().Reverse()) &&
            memory.ArchivedDecisions()!.SequenceEqual(decisions),
            "Forgetting all visits and choices clears familiarity while inspection keeps the newest sixteen draws");

        var history = new MemoryRetention();
        history.Remember(0, "activity", "expired", null, null, 1);
        history.Remember(1799, "activity", "first", null, null, .5);
        history.Remember(1800, "activity", "faint", null, null, .01);
        history.Remember(1801, "activity", "last", null, null, 1);
        history.Decay(1801, 60);
        var saved = history.Snapshot();
        IntelligenceChecks.Check(saved.Select(e => e.Text).SequenceEqual(["first", "last"]) &&
            saved[0].Salience == .5 * Math.Exp(-.1),
            "Decay uses elapsed time while age and salience independently remove episodes in order");
        var restored = new MemoryRetention();
        restored.RestoreEntries(saved);
        history.Decay(1831, 30);
        restored.Decay(1831, 30);
        var resumed = restored.Snapshot();
        IntelligenceChecks.Check(resumed.SequenceEqual(history.Snapshot()) &&
            resumed[0].Salience == saved[0].Salience * Math.Exp(-.05) && saved[0].Salience == .5 * Math.Exp(-.1),
            "Reload resumes decay without changing an earlier memory snapshot");

        var events = Enumerable.Range(0, 5).Select(i => new TownEvent
            { Id = $"event-{i}", Kind = "gathering", Title = $"Story {i}", Resolved = i == 0 }).ToDictionary(e => e.Id);
        var news = new KnowledgeSharing(events);
        var speaker = new IntelligenceWorld(capacity: 1, vehicleCapacity: 0).Residents[0];
        var source = new MemoryRetention();
        var recipient = new MemoryRetention();
        foreach (var incident in events.Values) news.Witness(source, incident, 0);
        news.Share(speaker, source, recipient, 1);
        news.Share(speaker, source, recipient, 2);
        IntelligenceChecks.Check(recipient.Information.Keys.SequenceEqual(["event-1", "event-2", "event-3"]) &&
            recipient.Count == 3 && recipient.Information["event-1"] == new KnownInformation("event-1", 1, speaker.Id, .9),
            "Sharing skips resolved stories, keeps three in confidence order and ignores duplicates");
        var first = events["event-1"];
        news.Witness(recipient, first, 3);
        IntelligenceChecks.Check(first.KnownBy == 2 && recipient.Information[first.Id] == new KnownInformation(first.Id, 3, null, 1),
            "Direct observation improves confidence without counting a listener twice");
        news.Expire(recipient, 1203);
        IntelligenceChecks.Check(first.KnownBy == 2 && recipient.Information.Count == 1 && events["event-2"].KnownBy == 1,
            "Event information survives exactly 1200 seconds from the most reliable observation");
        news.Expire(recipient, 1204);
        IntelligenceChecks.Check(first.KnownBy == 1 && recipient.Discovered.Count == 0 && source.Discovered.Count == 5,
            "A listener forgetting a response site leaves the speaker's knowledge intact");

        var train = new TownEvent { Id = "event-5", Kind = "train", Title = "Chicago train" };
        events.Add(train.Id, train);
        var witness = new MemoryRetention();
        news.Witness(witness, train, 1300);
        news.Share(speaker, witness, recipient, 1301);
        IntelligenceChecks.Check(recipient.Information[train.Id].SourceId == speaker.Id && train.KnownBy == 2 &&
            recipient.Discovered.Ordered is ["platform"], "Train news shared in conversation teaches the platform itself");
        news.Expire(recipient, 2502);
        IntelligenceChecks.Check(recipient.Discovered.Contains("platform") && train.KnownBy == 1,
            "Forgetting an old arrival leaves the permanent platform discovery intact");
        var places = new Discoveries();
        places.Add("station-wait");
        IntelligenceChecks.Check(places.Ordered is ["platform", "station-wait"], "Knowing the waiting benches reveals the platform");
    }
}
