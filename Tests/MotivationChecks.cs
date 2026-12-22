using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Intelligence.Motivation;
using IsometricTownSimulation.Intelligence.Perception;

/// <summary>Checks need and emotion changes independently of activity selection.</summary>
internal static class MotivationChecks
{
    internal static void Run()
    {
        var traits = new Personality(.5, .5, .5, .5, .5, .5, .5, .5, .5, .5, .5);
        var needs = new NeedState(.5, .5, .5, .5, .5, .5, .5);
        var intent = new AgentIntent("evening", "", 0, 0, false, true, false, null, null, null, "sleeping", 0, []);
        var inside = new AgentSample(0, 0, 0, true, false, true, null, "");
        var outside = inside with { Inside = false };

        // The previous intent only gives the benefits of sleeping or eating once physically inside.
        var sleeping = NeedDynamics.Advance(needs, traits, inside, intent, true, false, 10, 9, true);
        var waking = NeedDynamics.Advance(needs, traits, inside, intent with { Gesture = "waking" }, true, false, 10, 9, true);
        var exposed = NeedDynamics.Advance(needs, traits, outside, intent, true, true, 10, 9, true);
        IntelligenceChecks.Check(Close(sleeping.Fatigue, .43) && Close(sleeping.Hunger, .513) && Close(waking.Hunger, .44),
            "Sleeping relieves fatigue and waking relieves hunger");
        IntelligenceChecks.Check(Close(sleeping.Comfort, .475) && Close(exposed.Comfort, .54) && Close(exposed.Safety, .53)
            && Close(exposed.Fatigue, .5085) && Close(exposed.WorkObligation, .516),
            "Rain affects exposed residents while work pressure follows the schedule");

        var missing = NeedDynamics.Advance(needs, traits, default, intent, true, false, 10, 9, false);
        var crowded = NeedDynamics.Advance(needs, traits, outside, intent, true, false, 10, 9, false);
        IntelligenceChecks.Check(Close(missing.Comfort, .496) && Close(crowded.Comfort, .511) && Close(missing.Social, .51),
            "Missing observations still age needs without crowding");

        var emotion = new EmotionState(.1, .2, .3);
        IntelligenceChecks.Check(EmotionDynamics.Advance(emotion, needs, traits, EmotionDynamics.Blend(0)) == emotion,
            "Zero elapsed time preserves emotions");
        var response = EmotionDynamics.Advance(emotion, needs, traits, .5);
        IntelligenceChecks.Check(Close(response.Valence, 0) && Close(response.Arousal, .35) && Close(response.Stress, .3125),
            "Emotional pressure uses the resident's traits and the tick's updated needs");

        var satisfied = NeedDynamics.Apply(needs, new(Hunger: -.8, Stimulation: .6, Comfort: -.25));
        IntelligenceChecks.Check(satisfied == (needs with { Hunger = 0, Stimulation = 1, Comfort = .25 })
            && EmotionDynamics.AfterSatisfaction(new(.95, .2, .05)) == new EmotionState(1, .2, 0),
            "Immediate activity effects respect need and emotion bounds");
    }

    private static bool Close(double actual, double expected) => Math.Abs(actual - expected) < 1e-12;
}
