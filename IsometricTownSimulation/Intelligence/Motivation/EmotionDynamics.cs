namespace IsometricTownSimulation.Intelligence.Motivation;

/// <summary>
/// Calculates how unmet needs and the immediate relief of completing an activity affect a resident's emotions.
/// </summary>
internal static class EmotionDynamics
{
    /// <summary>Computes the fraction of the emotional response shared by all residents this tick.</summary>
    /// <param name="dt">Length of the update in simulation seconds.</param>
    /// <returns>Fraction of the gap to the target emotion closed using an 18-second time constant.</returns>
    internal static double Blend(double dt) => 1 - Math.Exp(-dt / 18);

    /// <summary>Adjusts mood, arousal and stress using the needs already updated for this tick.</summary>
    /// <param name="emotion">Emotional state before the update.</param>
    /// <param name="needs">Updated needs used to estimate pressure.</param>
    /// <param name="traits">Personality governing sensitivity to stress.</param>
    /// <param name="blend">Fraction of the gap to each target to close this tick.</param>
    /// <returns>Updated valence, arousal and stress within their respective bounds.</returns>
    internal static EmotionState Advance(in EmotionState emotion, in NeedState needs, Personality traits, double blend)
    {
        var pressure = (needs.Hunger + needs.Fatigue + needs.Safety + needs.Comfort + needs.WorkObligation * .5) / 4.5;
        return new(
            Math.Clamp(emotion.Valence + ((.4 - pressure) - emotion.Valence) * blend, -1, 1),
            Math.Clamp(emotion.Arousal + (pressure - emotion.Arousal) * blend, 0, 1),
            Math.Clamp(emotion.Stress + (pressure * (.3 + .7 * traits.Neuroticism) - emotion.Stress) * blend, 0, 1));
    }

    /// <summary>Improves mood and relieves stress when an activity satisfies a need.</summary>
    /// <param name="emotion">Emotional state before the activity finishes.</param>
    /// <returns>Improved valence and reduced stress with arousal unchanged.</returns>
    internal static EmotionState AfterSatisfaction(in EmotionState emotion) =>
        emotion with { Valence = Math.Clamp(emotion.Valence + .15, -1, 1), Stress = Math.Clamp(emotion.Stress - .12, 0, 1) };

    internal static EmotionState AfterConversation(in EmotionState emotion) =>
        emotion with { Valence = Math.Clamp(emotion.Valence + .2, -1, 1) };

    internal static EmotionState AfterGrievance(in EmotionState emotion) =>
        emotion with { Valence = Math.Min(-.25, emotion.Valence), Stress = Math.Clamp(emotion.Stress + .18, 0, 1) };
}
