using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Intelligence.Motivation;
using IsometricTownSimulation.Intelligence.Perception;
using IsometricTownSimulation.Intelligence.Social;

/// <summary>Exercises invitation thresholds, trust changes and bounded social memory.</summary>
internal static class SocialChecks
{
    internal static void Run()
    {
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
}
