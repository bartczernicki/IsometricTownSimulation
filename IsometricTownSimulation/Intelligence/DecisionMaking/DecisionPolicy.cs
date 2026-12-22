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
    public static double SocialAcceptance(Personality p, Needs needs, Emotion emotion, double trust, double sociability = 1) =>
        SocialAcceptanceCore(p, new NeedState(needs), new EmotionState(emotion), trust, sociability);

    internal static double SocialAcceptanceCore(Personality p, in NeedState needs, in EmotionState emotion,
        double trust, double sociability) =>
        Math.Clamp((.08 + .43 * p.Extraversion + .19 * p.Agreeableness + .24 * needs.Social +
            .13 * trust - .3 * emotion.Stress - .16 * needs.Fatigue) * sociability, .01, .98);

    public static double Utility(Personality p, Needs n, string activity, double distance, double preference,
        double schedule, bool rain, double familiarity, double sociality = 1) =>
        UtilityCore(p, new NeedState(n), activity, distance, preference, schedule, rain, familiarity, sociality);

    // Score all candidates against the same state without copying seven doubles per candidate.
    internal static double UtilityCore(Personality p, in NeedState n, string activity, double distance, double preference,
        double schedule, bool rain, double familiarity, double sociality)
    {
        var value = activity switch
        {
            "eat" => 3.5 * n.Hunger + .25 * p.Generosity,
            "rest" => 3.4 * n.Fatigue + .7 * n.Comfort + .2 * p.Patience,
            "socialize" => sociality * (2.8 * n.Social + 1.7 * p.Extraversion + .5 * p.Agreeableness),
            "read" => 2.1 * n.Stimulation + 1.35 * p.Openness + .7 * p.Curiosity,
            "explore" => 1.8 * n.Stimulation + 1.5 * p.Curiosity + .6 * p.RiskTolerance,
            "work" or "deliver" => 3.1 * n.WorkObligation + 1.2 * p.Conscientiousness + .7 * p.Punctuality,
            "assist" => 1.6 * p.Generosity + 1.1 * p.Agreeableness + .8 * p.RiskTolerance,
            "shelter" => 3 * n.Safety + 2 * n.Comfort + (rain ? 2 : -.7) + p.Neuroticism,
            _ => n.Stimulation + .5 * p.Openness
        };
        return value + preference * .65 + schedule * (1 + p.Punctuality) +
            familiarity * p.Habit * .5 - distance * (.013 + .012 * (1 - p.Patience));
    }

    public static IReadOnlyList<double> Softmax(IReadOnlyList<double> utilities, double temperature)
    {
        if (!double.IsFinite(temperature) || temperature <= 0) throw new ArgumentOutOfRangeException(nameof(temperature));
        // Callers may retain the result or reuse their input. Give them their
        // own array and use the same calculation as the world's scratch buffer.
        var result = utilities.ToArray();
        SoftmaxInPlace(result, temperature);
        return result;
    }

    // Accumulate in candidate order. Even a small change in rounding can
    // shift a probability threshold and redirect a seeded choice.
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
