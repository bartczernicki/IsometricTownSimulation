using System.Text.Json;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Intelligence.Motivation;
using IsometricTownSimulation.Intelligence.Perception;
using IsometricTownSimulation.Intelligence.Social;

/// <summary>Exercises invitation thresholds, trust changes and bounded social memory.</summary>
internal static class SocialChecks
{
    internal static void Run()
    {
        InvitationOutcomes();
        var resident = new AgentSample(0, 0, 0, true, false, false, null, "standing");
        var walker = resident with { Id = 1, X = 3, Moving = true };
        IntelligenceChecks.Check(ConversationPolicy.ShouldInitiate(resident, .35, 1) &&
            !ConversationPolicy.ShouldInitiate(resident, .34, 1) &&
            !ConversationPolicy.ShouldInitiate(resident, .8, 0), "social need and sociability gate invitations");
        IntelligenceChecks.Check(!ConversationPolicy.ShouldInitiate(walker, .8, 1) && ConversationPolicy.CanMeet(resident, walker),
            "a passing walker can receive an invitation at the edge of the conversation range");
        IntelligenceChecks.Check(!ConversationPolicy.CanMeet(resident, walker with { X = 3.01 }) &&
            !ConversationPolicy.CanMeet(resident, walker with { Inside = true }) &&
            !ConversationPolicy.CanMeet(resident, walker with { VehicleId = 0 }) &&
            !ConversationPolicy.CanMeet(resident, walker with { Active = false }), "physical barriers prevent meetings");
        IntelligenceChecks.Check(ConversationPolicy.IsAvailable(null, true, 10, 10, 10) &&
            !ConversationPolicy.IsAvailable(null, true, 11, 10, 10) &&
            !ConversationPolicy.IsAvailable(null, false, 0, 11, 10) &&
            !ConversationPolicy.IsAvailable(1, false, 0, 0, 10), "commitments and cooldowns end at their deadline");

        var traits = new Personality(.5, .5, .5, .5, .5, .5, .5, .5, .5, .5, .5);
        var needs = new NeedState(.1, .1, .5, .1, .1);
        var emotion = new EmotionState(.1, .2, .1);
        var stranger = ConversationPolicy.Acceptance(traits, needs, emotion, null, 1);
        IntelligenceChecks.Check(stranger == ConversationPolicy.Acceptance(traits, needs, emotion, new(1, .1, .2, 0, 0), 1) &&
            stranger < ConversationPolicy.Acceptance(traits, needs, emotion, new(1, .9, .2, 0, 0), 1),
            "initial trust is .1 and greater trust increases acceptance");

        Dictionary<int, Relationship> contacts = [];
        RelationshipDynamics.Update(contacts, 0, 1, .08, 10, true);
        IntelligenceChecks.Check(contacts[1] == new Relationship(1, .15 + .08, .1 + .08, 1, 10), "first conversation establishes trust");
        RelationshipDynamics.Update(contacts, 0, 1, -.25, 11, false);
        IntelligenceChecks.Check(contacts[1] == new Relationship(1, 0, 0, 1, 11), "disputes lower trust without increasing conversations");
        RelationshipDynamics.Update(contacts, 0, 2, 1, 12, true);
        RelationshipDynamics.Decay(contacts, 14412, 7200, []);
        IntelligenceChecks.Check(!contacts.ContainsKey(1) && contacts[2] == new Relationship(2, Math.Exp(-1), Math.Exp(-1), 1, 12),
            "decay uses time since the last update and contact expiry uses time since the last meeting");

        contacts.Clear();
        for (var id = 1; id <= 32; id++) RelationshipDynamics.Update(contacts, 0, id, .08, 10, true);
        RelationshipDynamics.Update(contacts, 0, 33, .08, 20, true);
        IntelligenceChecks.Check(contacts.Count == 32 && !contacts.ContainsKey(1) && contacts.ContainsKey(33),
            "overflow removes the first equally ranked contact and preserves the newest");
    }

    private static void InvitationOutcomes()
    {
        // The first draws are outside the acceptance range [.01, .98].
        // The second draw after hesitation would have triggered a false grievance.
        const ulong highThenLow = 6753; // .9975, .0074
        const ulong lowThenGrievance = 196; // .0042, .3438
        var world = new IntelligenceWorld(1946, 6, 0, expanded: true);
        var json = IntelligenceJsonContext.Default.WorldMemory;
        WorldMemory Snapshot() => JsonSerializer.Deserialize(world.ExportMemory(), json)!;
        AgentObservation[] neighbors = [new(1, 0, 1, true, false, false, null, "standing"),
            new(4, 0, 0, true, false, false, null, "standing"), new(5, 1, 0, true, false, false, null, "standing")];
        void Observe(double now) => world.Step(0, now, 12, "clear", 6, neighbors, []);
        var initial = Snapshot();
        initial.EventFrequency = 0;
        foreach (var resident in initial.Residents)
        {
            resident.NextThink = 60; // Keep automatic decisions out of this controlled encounter.
            resident.Emotion = new(-.6, .4, .8);
            resident.RandomState = resident.Id == 4 ? highThenLow : lowThenGrievance;
        }
        var start = JsonSerializer.Serialize(initial, json);
        world.ImportMemory(start);
        Observe(0);
        var before = world.ExportMemory();
        IntelligenceChecks.Check(!world.OfferConversation(4, 4) && world.ExportMemory() == before,
            "An ineligible encounter consumes no draws and changes no social state");
        var recipient = Snapshot().Residents[5];
        IntelligenceChecks.Check(!world.OfferConversation(4, 5), "A hesitant resident does not start a greeting");
        var held = world.ExportMemory();
        var after = Snapshot();
        var initiator = after.Residents[4];
        var stream = new SeededRandom(highThenLow);
        stream.Next();
        IntelligenceChecks.Check(initiator.RandomState == stream.State &&
            initiator.Memories is [{ Kind: "hesitation", OtherId: null }] && initiator.Cooldowns.Count == 0 &&
            initiator.Relationships.Count == 0 && initiator.Emotion == initial.Residents[4].Emotion &&
            JsonSerializer.Serialize(recipient) == JsonSerializer.Serialize(after.Residents[5]),
            "Hesitation consumes one initiator draw, leaves the recipient untouched and creates only a private memory");
        IntelligenceChecks.Check(!world.OfferConversation(4, 1) && world.ExportMemory() == held,
            "A hesitant resident cannot immediately approach someone else");
        IntelligenceChecks.Check(world.OfferConversation(5, 4) && world.GetIntent(4).PartnerId == 5 &&
            world.GetIntent(5).PartnerId == 4, "Hesitation allows an incoming invitation and reciprocal greeting");

        world.ImportMemory(held);
        Observe(0);
        IntelligenceChecks.Check(world.OfferConversation(4, 5), "Reload clears the transient outgoing delay");
        world.ImportMemory(start);
        Observe(0);
        world.OfferConversation(4, 5);
        Observe(5.99);
        IntelligenceChecks.Check(!world.OfferConversation(4, 5), "The initiator waits six seconds before retrying");
        Observe(6);
        IntelligenceChecks.Check(world.OfferConversation(4, 5), "A retry is permitted at the six-second deadline");

        initial.Residents[4].RandomState = lowThenGrievance;
        initial.Residents[5].RandomState = highThenLow;
        world.ImportMemory(JsonSerializer.Serialize(initial, json));
        Observe(0);
        IntelligenceChecks.Check(!world.OfferConversation(4, 5), "A genuine refusal prevents a greeting");
        after = Snapshot();
        initiator = after.Residents[4];
        recipient = after.Residents[5];
        IntelligenceChecks.Check(initiator.Cooldowns[5] == 6 && recipient.Cooldowns[4] == 6 &&
            recipient.RandomState == stream.State && initiator.Memories is [{ Kind: "social", OtherId: 5 }, { Kind: "grievance" }] &&
            recipient.Memories is [{ Kind: "grievance" }] && initiator.Relationships.Count == 1 &&
            recipient.Relationships.Count == 1, "Only a recipient's refusal can trigger the pair cooldown and grievances");
    }
}
