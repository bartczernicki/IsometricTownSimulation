using System.Text.Json.Nodes;
using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Intelligence.Memory;
using IsometricTownSimulation.Intelligence.Social;

namespace IsometricTownSimulation.Intelligence;

public sealed partial class IntelligenceWorld
{
    /// <summary>Checks the original reason, ownership and outcome of each kind of resident commitment.</summary>
    internal static void CheckDecisionLifecycle()
    {
        CheckDecisionOrigins();
        CheckRetainedDecisions();
        CheckDutyOwnership();
        CheckConversationDecisions();
        CheckEmergencyDecision();
        Console.WriteLine("PASS · decision origins, preview, continuation, assignments, conversations, emergency preemption and reload");
    }

    private static void RequireDecision(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Decision lifecycle check failed: " + message);
    }

    private static void CheckDecisionOrigins()
    {
        // The newsboy can choose work through softmax or receive the very same shift from a scheduler.
        var world = TraceWorld("shift-0");
        void Think(double time) => world.Step(0, time, 10, "clear", 1,
            [new(0, 100, 100, true, false, false, null, "standing")], []);
        Think(1);
        var original = world.GetCurrentDecision(0)!;
        RequireDecision(original is { DecisionType: DecisionType.ProbabilisticChoice, DestinationId: "shift-0",
            ProbabilisticTrace.CandidateCount: 1, Outcome: DecisionOutcome.Pending }, "An available shift can win a softmax draw");
        world.minds[0].Memory.Discovered.Add("clock");
        Think(2);
        var before = world.ExportMemory();
        var report = world.Inspect(0);
        var preview = report.Sections.Single(s => s.Title == "Live choices");
        var expected = world.EvaluateChoices(0).OrderByDescending(c => c.Probability).Select(c => (double?)c.Probability);
        RequireDecision(preview.Rows.Select(row => row.Fraction).SequenceEqual(expected) &&
            preview.Rows.All(row => row.Fraction is { } p && row.Value == InspectorRow.Chance(p)) &&
            InspectorRow.Chance(.036) == "3.60%" && InspectorRow.Chance(.00001) == "<0.01%" &&
            InspectorRow.Chance(.99999) == ">99.99%", "Live choices rank destinations by chance and show plain percentages");
        RequireDecision(preview.Rows.Count == 2 && world.Inspect(0, false).DecisionHistory is null &&
            report.CurrentDecision is { ProbabilisticTrace.CandidateCount: 1,
                Commitment: { Type: DecisionType.ContinuedCommitment, RemainingSeconds: > 0 } } active &&
            active.DecisionId == original.DecisionId &&
            world.GetDecisionHistory(0).Count == 1 && world.ExportMemory() == before,
            "A protected journey retains the original alternatives while a read-only preview includes newly discovered sites");

        // Filling the behavioral memory must not remove the evidence for an unfinished trip.
        for (var i = 0; i < MemoryRetention.EntryLimit; i++)
            world.minds[0].Memory.Remember(world.Elapsed, "information", $"News {i}", null, null, .5);
        world.ImportMemory(world.ExportMemory());
        RequireDecision(world.minds[0].Memory.Snapshot().All(e => e.Decision is null) &&
            world.GetCurrentDecision(0)?.ProbabilisticTrace?.DecisionId == original.DecisionId,
            "The active draw survives eviction and reload without displacing a newer episode");

        var shift = world.GetSchedule(0).Single(s => s.Activity == "work");
        var trigger = new DecisionTrigger("shift", "Reporting for work.", shift.StartHour, shift.EndHour);
        RequireDecision(world.RequestActivity(0, "shift-0", true, DecisionType.ScheduledObligation, trigger),
            "A scheduled shift can take ownership of the same destination");
        var duty = world.GetCurrentDecision(0)!;
        RequireDecision(duty.DecisionType == DecisionType.ScheduledObligation && duty.Trigger == trigger &&
            duty.ProbabilisticTrace is null && duty.InterruptedDecisionId == original.DecisionId &&
            world.GetDecisionTraces(0).Single().Outcome == DecisionOutcome.Interrupted,
            "A schedule supplies its own evidence and links back to the displaced draw");
        world.ImportMemory(world.ExportMemory());
        RequireDecision(world.GetCurrentDecision(0)?.DecisionId == duty.DecisionId, "A resumable obligation keeps its ID");

        RequireDecision(world.RequestActivity(0, "cafe", true), "An outdoor appointment is possible in dry weather");
        world.SetClockWhilePaused(10, "rain");
        RequireDecision(world.GetDecisionHistory(0) is
            [{ DecisionType: DecisionType.ReactiveDecision, DestinationId: "diner", ProbabilisticTrace: null },
             { DecisionType: DecisionType.AssignedActivity, DestinationId: "cafe", Outcome: DecisionOutcome.Abandoned }, ..],
            "Closing the café in rain triggers an indoor fallback without sampling another destination");

        var staff = new IntelligenceWorld(capacity: 3, vehicleCapacity: 0, expanded: true);
        staff.Step(0, 0, 10, "clear", 3, [new(2, 30, 30, true, false, false, null, "standing")], []);
        RequireDecision(staff.GetCurrentDecision(2) is { DecisionType: DecisionType.ScheduledObligation,
            DestinationId: "shift-2", Trigger: { StartHour: not null, EndHour: not null }, ProbabilisticTrace: null },
            "The mechanic's automatic morning shift cites its scheduled hours");
    }

    private static void CheckDutyOwnership()
    {
        var world = TraceWorld("clock");
        world.ObserveTrace(1);
        var episodes = world.minds[0].Memory.Count;
        var first = new object();
        var next = new object();
        var arrival = new AgentIntent("gathering", "Walking to the group.", 5, 4, true, false, false,
            null, null, "fountain", "walking", 10, []);
        var trigger = new DecisionTrigger("gathering", "Invited to the square.", Eligibility: "Nearby and free.");
        void Join(object owner, AgentIntent intent) => world.Assign(0, intent, owner, DecisionType.AssignedActivity, trigger);
        Join(first, arrival);
        var id = world.GetCurrentDecision(0)!.DecisionId;
        RequireDecision(!world.RequestActivity(0, "clock", urgent: true) && world.GetCurrentDecision(0)?.DecisionId == id,
            "An errand cannot silently replace an active physical duty");
        Join(first, arrival with { Travelling = false, Gesture = "talking", Narrative = "Speaking to neighbors." });
        RequireDecision(world.GetCurrentDecision(0)?.DecisionId == id && world.GetDecisionHistory(0).Count == 2,
            "Changing a gesture and travel phase keeps one assignment");
        Join(next, arrival);
        var replacement = world.GetCurrentDecision(0)!;
        world.ReleaseDuty(0, first, DecisionOutcome.Completed, "Previous group dispersed.");
        RequireDecision(replacement.InterruptedDecisionId == id && replacement.DecisionId > id &&
            world.GetCurrentDecision(0)?.DecisionId == replacement.DecisionId && world.Assigned(0),
            "A stale release cannot close the replacement assignment");
        var copy = TraceWorld();
        copy.ImportMemory(world.ExportMemory());
        RequireDecision(copy.GetCurrentDecision(0) is null && copy.GetDecisionHistory(0)[0].Outcome == DecisionOutcome.Interrupted,
            "A transient host assignment closes on reload");
        world.ReleaseDuty(0, next, DecisionOutcome.Completed, "Group dispersed.");
        RequireDecision(world.GetCurrentDecision(0) is null && world.GetDecisionHistory(0)[0].Outcome == DecisionOutcome.Completed,
            "The owning controller can complete the assignment");

        for (var i = 0; i < 20; i++)
            RequireDecision(world.RequestActivity(0, i % 2 == 0 ? "clock" : "fountain", true), "Repeated errand accepted");
        var history = world.GetDecisionHistory(0);
        RequireDecision(history.Count == 16 && history.Zip(history.Skip(1)).All(pair => pair.First.DecisionId > pair.Second.DecisionId) &&
            history.Count(d => d.Outcome == DecisionOutcome.Pending) == 1 &&
            world.minds[0].Memory.Count == episodes && world.GetDecisionTraces(0).Count == 1,
            "Mixed history remains bounded and leaves behavioral memory and prior softmax evidence intact");

        Join(first, arrival);
        world.Step(0, 2, 10, "clear", 0, [], []);
        world.ReleaseDuty(0, first, DecisionOutcome.Completed, "Late release.");
        RequireDecision(!world.Assigned(0) && world.GetDecisionHistory(0)[0].Outcome == DecisionOutcome.Interrupted,
            "Deactivation frees the resident and ignores the old controller's late release");
        world.ObserveTrace(3);
        RequireDecision(world.GetCurrentDecision(0)?.DecisionType == DecisionType.ProbabilisticChoice,
            "The returning resident can make a fresh choice");
    }

    private static void CheckConversationDecisions()
    {
        var world = new IntelligenceWorld(capacity: 2, vehicleCapacity: 0);
        world.Configure("eventFrequency", 0);
        foreach (var mind in world.minds) mind.NextThink = 300;
        void Meet(double time) => world.Step(0, time, 12, "clear", 2,
            [new(0, 0, 0, true, false, false, null, "standing"), new(1, 1, 0, true, false, false, null, "standing")], []);
        Meet(0);
        const ulong hesitate = 6753; // First draw above .98, second below .01.
        var speaker = world.minds[0];
        var listener = world.minds[1];
        speaker.Random.State = listener.Random.State = hesitate;
        RequireDecision(!world.OfferConversation(0, 1) && listener.Random.State == hesitate, "Hesitation stays private");
        Meet(6);
        RequireDecision(!world.OfferConversation(0, 1) && world.GetDecisionHistory(0).Count == 0 &&
            world.GetDecisionHistory(1).Count == 0, "Hesitation and refusal never start a social commitment");

        Meet(12);
        speaker.Random.State = 196; // First draw below .01.
        var a = new SeededRandom(speaker.Random.State).Next();
        var b = new SeededRandom(listener.Random.State).Next();
        double Threshold(Mind m) => ConversationPolicy.Acceptance(m.Identity.Personality, m.Needs, m.Emotion, null, world.sociability);
        var willingness = Threshold(speaker);
        var acceptance = Threshold(listener);
        RequireDecision(world.OfferConversation(0, 1), "Both residents accept");
        var left = world.GetCurrentDecision(0)!;
        var right = world.GetCurrentDecision(1)!;
        RequireDecision(left is { DecisionType: DecisionType.SocialDecision, SocialEvidence: { PartnerId: 1, IsInitiator: true } l } &&
            right is { DecisionType: DecisionType.SocialDecision, SocialEvidence: { PartnerId: 0, IsInitiator: false } r } &&
            left.DecisionId != right.DecisionId && l.InteractionId == r.InteractionId &&
            l.Willingness == willingness && l.Acceptance == acceptance &&
            l.InitiatorDraw == a && l.RecipientDraw == b && r.InitiatorDraw == a && r.RecipientDraw == b,
            "Both perspectives share the actual draws, thresholds and interaction ID");
        var saved = world.ExportMemory();
        Meet(speaker.GreetingUntil);
        RequireDecision(world.GetCurrentDecision(0)?.DecisionId == left.DecisionId, "Greeting and conversation share one decision");
        Meet(speaker.CommitmentUntil);
        bool BothEnded(DecisionOutcome outcome) => world.minds.All(m =>
            world.GetDecisionHistory(m.Identity.Id).Single().Outcome == outcome && world.GetCurrentDecision(m.Identity.Id) is null);
        RequireDecision(BothEnded(DecisionOutcome.Completed), "Both residents finish the conversation");
        var before = world.ExportMemory();
        void RejectChange(Action<JsonNode> change)
        {
            var modified = JsonNode.Parse(saved)!;
            change(modified["residents"]![1]!["decisions"]![0]!);
            try { world.ImportMemory(modified.ToJsonString()); }
            catch (InvalidDataException)
            {
                RequireDecision(world.ExportMemory() == before, "Rejected evidence leaves the live town untouched");
                return;
            }
            throw new InvalidOperationException("Invalid decision history loaded");
        }
        RejectChange(d => d["decisionId"] = left.DecisionId);
        RejectChange(d => d["decisionType"] = (int)DecisionType.ContinuedCommitment);
        RejectChange(d => d["priority"] = 42);
        RejectChange(d => d["socialEvidence"]!["recipientDraw"] = 1);
        RejectChange(d => d["socialEvidence"]!.AsObject().Remove("initiatorDraw"));
        RejectChange(d => d["socialEvidence"]!["recipientDraw"] = b / 2);
        world.ImportMemory(saved);
        RequireDecision(BothEnded(DecisionOutcome.Interrupted), "A discarded conversation closes for both residents on reload");
        Meet(world.Elapsed);
        speaker.Random.State = listener.Random.State = 196;
        RequireDecision(world.OfferConversation(0, 1), "A new conversation can start after reload");
        world.NotifyInterrupted(1, "Called away.");
        RequireDecision(world.minds.All(m => world.GetDecisionHistory(m.Identity.Id) is
            [{ Outcome: DecisionOutcome.Interrupted }, { Outcome: DecisionOutcome.Interrupted }] &&
            world.GetCurrentDecision(m.Identity.Id) is null), "Interrupting one partner closes both active decisions");
    }

    private static void CheckEmergencyDecision()
    {
        var world = new IntelligenceWorld(capacity: 4, vehicleCapacity: 0);
        world.Configure("eventFrequency", 0);
        world.Configure("sociability", 0);
        var witnesses = world.Residents.Select(r => new AgentObservation(r.Id, 5, 4, true, false, false, null, "standing")).ToArray();
        world.Step(0, 0, 12, "clear", 4, witnesses, []);
        foreach (var witness in witnesses)
            RequireDecision(world.RequestActivity(witness.Id, "fountain", true), "Witness has an existing commitment");
        var incident = world.NotifyEvent("emergency", "Urgent assistance at the square", 5, 4, 100);
        world.Step(2, 2, 12, "clear", 4, witnesses, []);
        RequireDecision(witnesses.Any(w => world.GetDecisionHistory(w.Id) is
            [{ DecisionType: DecisionType.EmergencyOverride, ProbabilisticTrace: null } response,
             { DecisionType: DecisionType.AssignedActivity, Outcome: DecisionOutcome.Interrupted } prior, ..] &&
            response.Trigger.EventId == incident.Id && response.InterruptedDecisionId == prior.DecisionId),
            "The emergency branch identifies its incident and displaced activity");
    }
}
