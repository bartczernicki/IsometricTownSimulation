using IsometricTownSimulation.Intelligence.Perception;

namespace IsometricTownSimulation.Intelligence.Motivation;

/// <summary>
/// Calculates how time, personality, surroundings and completed activities change a resident's needs.
/// </summary>
internal static class NeedDynamics
{
    /// <summary>
    /// Advances all seven needs using the previous intent and the current physical observation.
    /// A missing observation supplies a default sample, so needs still change without crowd pressure.
    /// </summary>
    internal static NeedState Advance(in NeedState needs, Personality traits, in AgentSample observed,
        AgentIntent intent, bool onDuty, bool workingHours, double dt, int crowdCount, bool raining)
    {
        var sheltered = observed.Inside;
        var crowding = observed is { Active: true, Inside: false } ? crowdCount / 9d : 0;
        var atHome = sheltered && onDuty && intent.Activity == "evening" && intent.Inside;
        var sleeping = atHome && intent.Gesture == "sleeping";
        var meal = atHome && !sleeping && intent.Gesture is "relaxing" or "waking";
        return new(
            Clamp(needs.Hunger + dt * (meal ? -.006 : .0013)),
            Clamp(needs.Fatigue + dt * (sleeping ? -.007 : .00085)),
            Clamp(needs.Social + dt * (.0005 + traits.Extraversion * .001)),
            Clamp(needs.Stimulation + dt * (.0005 + traits.Curiosity * .0011)),
            Clamp(needs.Safety + dt * (raining && !sheltered ? .003 : -.001)),
            Clamp(needs.WorkObligation + dt * (workingHours ? .0012 + .0008 * traits.Conscientiousness : -.0003)),
            Clamp(needs.Comfort + dt * (sheltered ? -.0025 : raining ? .004 : .0015 * crowding - .0004)));
    }

    /// <summary>Supplies the effects for an activity when a destination has no custom effects.</summary>
    internal static NeedDelta DefaultEffects(string activity) => activity switch
    {
        "eat" => new(Hunger: -.6),
        "rest" => new(Fatigue: -.5, Comfort: -.25),
        "socialize" => new(Social: -.32),
        "read" or "explore" => new(Stimulation: -.5),
        "shelter" => new(Safety: -.6, Comfort: -.6),
        "work" or "deliver" => new(Stimulation: -.25, WorkObligation: -.6),
        _ => new(Stimulation: -.25)
    };

    internal static NeedState AfterConversation(in NeedState needs) =>
        needs with { Social = Clamp(needs.Social - .4) };

    /// <summary>Applies an activity's immediate effects within the range of each need.</summary>
    internal static NeedState Apply(in NeedState needs, NeedDelta delta) =>
        new(Clamp(needs.Hunger + delta.Hunger), Clamp(needs.Fatigue + delta.Fatigue),
            Clamp(needs.Social + delta.Social), Clamp(needs.Stimulation + delta.Stimulation),
            Clamp(needs.Safety + delta.Safety), Clamp(needs.WorkObligation + delta.WorkObligation),
            Clamp(needs.Comfort + delta.Comfort));

    private static double Clamp(double value) => Math.Clamp(value, 0, 1);
}
