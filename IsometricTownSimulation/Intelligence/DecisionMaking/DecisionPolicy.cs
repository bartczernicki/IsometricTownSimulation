using IsometricTownSimulation.Intelligence.Motivation;

namespace IsometricTownSimulation.Intelligence.DecisionMaking;

/// <summary>
/// Calculates scores and probabilities for residents' activity choices and social invitations.
/// </summary>
/// <remarks>
/// <see cref="Utility"/> scores an activity using the resident's needs, personality, and context,
/// including schedule, travel distance, and familiarity. <see cref="Softmax"/> turns candidate
/// scores into probabilities. A higher temperature spreads probability more evenly across options.
/// <see cref="SocialAcceptance"/> estimates how likely a resident is to accept an invitation
/// based on traits, social need, fatigue, stress, trust, and the town's sociability setting.
/// </remarks>
public static class DecisionPolicy
{
    /// <summary>Estimates one resident's willingness to start or accept a conversation.</summary>
    /// <param name="p">Personality traits of the resident considering the invitation.</param>
    /// <param name="needs">Current social need and fatigue.</param>
    /// <param name="emotion">Current emotional state supplying the stress level.</param>
    /// <param name="trust">Resident's trust in the other person.</param>
    /// <param name="sociability">Town multiplier applied before clamping willingness.</param>
    /// <returns>Probability of agreement, clamped to the range 0.01 through 0.98.</returns>
    public static double SocialAcceptance(Personality p, Needs needs, Emotion emotion, double trust, double sociability = 1) =>
        SocialAcceptanceCore(p, new NeedState(needs), new EmotionState(emotion), trust, sociability);

    /// <summary>Combines social need, traits and trust with the effects of fatigue and stress.</summary>
    /// <param name="p">Personality traits of the resident considering the invitation.</param>
    /// <param name="needs">Current social need and fatigue.</param>
    /// <param name="emotion">Current emotional state supplying the stress level.</param>
    /// <param name="trust">Resident's trust in the other person.</param>
    /// <param name="sociability">Town multiplier applied before clamping willingness.</param>
    /// <returns>Willingness to participate, clamped to the range 0.01 through 0.98.</returns>
    internal static double SocialAcceptanceCore(Personality p, in NeedState needs, in EmotionState emotion,
        double trust, double sociability) =>
        Math.Clamp((.08 + .43 * p.Extraversion + .19 * p.Agreeableness + .24 * needs.Social +
            .13 * trust - .3 * emotion.Stress - .16 * needs.Fatigue) * sociability, .01, .98);

    /// <summary>Scores the appeal of an activity before destination-specific adjustments.</summary>
    /// <param name="p">Resident traits used to weight motives and travel cost.</param>
    /// <param name="n">Resident's current unmet needs.</param>
    /// <param name="activity">Activity key selecting the relevant motives.</param>
    /// <param name="distance">Distance to the destination in world units.</param>
    /// <param name="preference">Resident's learned preference for the activity.</param>
    /// <param name="schedule">Combined importance of matching schedule entries.</param>
    /// <param name="rain">Whether rain increases the appeal of shelter.</param>
    /// <param name="familiarity">Fraction of the familiarity threshold reached by past visits.</param>
    /// <param name="sociality">Town multiplier for social motivation.</param>
    /// <returns>A utility score in which larger values indicate a stronger preference.</returns>
    public static double Utility(Personality p, Needs n, string activity, double distance, double preference,
        double schedule, bool rain, double familiarity, double sociality = 1) =>
        UtilityCore(p, new NeedState(n), activity, distance, preference, schedule, rain, familiarity, sociality, out _);

    /// <summary>Scores an activity and records the contribution of each motive for inspection.</summary>
    /// <param name="p">Resident traits used to weight motives and travel cost.</param>
    /// <param name="n">Resident's unmet needs, passed by reference to avoid a copy for each candidate.</param>
    /// <param name="activity">Activity key selecting the relevant motives.</param>
    /// <param name="distance">Distance to the destination in world units.</param>
    /// <param name="preference">Resident's learned preference for the activity.</param>
    /// <param name="schedule">Combined importance of matching schedule entries.</param>
    /// <param name="rain">Whether rain increases the appeal of shelter.</param>
    /// <param name="familiarity">Fraction of the familiarity threshold reached by past visits.</param>
    /// <param name="sociality">Town multiplier for social motivation.</param>
    /// <param name="terms">Receives the individual contributions to the returned utility.</param>
    /// <returns>The sum of the activity and context contributions.</returns>
    internal static double UtilityCore(Personality p, in NeedState n, string activity, double distance, double preference,
        double schedule, bool rain, double familiarity, double sociality, out UtilityContributions terms)
    {
        terms = default;
        var value = activity switch
        {
            "eat" => terms.Hunger(3.5 * n.Hunger) + terms.Personality(.25 * p.Generosity),
            "rest" => terms.Fatigue(3.4 * n.Fatigue) + terms.Comfort(.7 * n.Comfort) + terms.Personality(.2 * p.Patience),
            "socialize" => terms.Socialize(2.8 * n.Social, 1.7 * p.Extraversion, .5 * p.Agreeableness, sociality),
            "read" => terms.Stimulation(2.1 * n.Stimulation) +
                terms.Personality(1.35 * p.Openness) + terms.Personality(.7 * p.Curiosity),
            "explore" => terms.Stimulation(1.8 * n.Stimulation) +
                terms.Personality(1.5 * p.Curiosity) + terms.Personality(.6 * p.RiskTolerance),
            "work" or "deliver" => terms.WorkObligation(3.1 * n.WorkObligation) +
                terms.Personality(1.2 * p.Conscientiousness) + terms.Personality(.7 * p.Punctuality),
            "assist" => terms.Personality(1.6 * p.Generosity) +
                terms.Personality(1.1 * p.Agreeableness) + terms.Personality(.8 * p.RiskTolerance),
            "shelter" => terms.Safety(3 * n.Safety) + terms.Comfort(2 * n.Comfort) +
                terms.Weather(rain ? 2 : -.7) + terms.Personality(p.Neuroticism),
            _ => terms.Stimulation(n.Stimulation) + terms.Personality(.5 * p.Openness)
        };
        return value + terms.Preference(preference * .65) + terms.Schedule(schedule * (1 + p.Punctuality)) +
            terms.Familiarity(familiarity * p.Habit * .5) + terms.TravelCost(-distance * (.013 + .012 * (1 - p.Patience)));
    }

    /// <summary>Converts utilities into selection probabilities while preserving the input scores.</summary>
    /// <param name="utilities">Finite candidate scores in evaluation order.</param>
    /// <param name="temperature">Positive, finite temperature. Higher values spread probability more evenly.</param>
    /// <returns>Probabilities in candidate order, or an empty array when there are no scores.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The temperature is nonpositive or nonfinite.</exception>
    /// <exception cref="ArgumentException">A candidate score is nonfinite.</exception>
    public static IReadOnlyList<double> Softmax(IReadOnlyList<double> utilities, double temperature)
    {
        if (!double.IsFinite(temperature) || temperature <= 0) throw new ArgumentOutOfRangeException(nameof(temperature));
        // Callers may retain the result or reuse their input. Give them their
        // own array and use the same calculation as the world's scratch buffer.
        var result = utilities.ToArray();
        SoftmaxInPlace(result, temperature);
        return result;
    }

    /// <summary>
    /// Subtracts the maximum score for numerical stability and normalizes exponential weights in place.
    /// Accumulating in candidate order keeps rounding at selection boundaries stable for seeded replays.
    /// </summary>
    /// <param name="utilities">Candidate scores to overwrite with probabilities in the same order.</param>
    /// <param name="temperature">Positive, finite temperature. Higher values spread probability more evenly.</param>
    /// <exception cref="ArgumentException">A candidate score is nonfinite.</exception>
    internal static void SoftmaxInPlace(Span<double> utilities, double temperature)
    {
        if (utilities.IsEmpty) return;
        var max = double.NegativeInfinity;
        foreach (var value in utilities)
        {
            if (!double.IsFinite(value)) throw new ArgumentException("Utilities must be finite.", nameof(utilities));
            if (value > max) max = value;
        }
        var sum = 0d;
        for (var i = 0; i < utilities.Length; i++)
        {
            utilities[i] = Math.Exp((utilities[i] - max) / temperature);
            sum += utilities[i];
        }
        for (var i = 0; i < utilities.Length; i++) utilities[i] /= sum;
    }
}
