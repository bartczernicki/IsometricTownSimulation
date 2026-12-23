namespace IsometricTownSimulation.Intelligence.DecisionMaking;

/// <summary>
/// Models semi-Markov activity timing. A resident draws a duration when an activity begins
/// and keeps that duration until completion or interruption.
/// </summary>
internal static class ActivityDuration
{
    /// <summary>Samples a lognormal duration in simulation seconds, scaled by the resident's patience.</summary>
    internal static double Sample(SeededRandom random, double baseline, double patience, string? gesture = null)
    {
        // Box–Muller consumes two draws in this order to keep seeded replays reproducible.
        var u = Math.Max(1e-12, random.Next());
        var normal = Math.Sqrt(-2 * Math.Log(u)) * Math.Cos(2 * Math.PI * random.Next());
        return Duration(baseline, patience, gesture, Math.Exp(normal * .3 - .045));
    }

    /// <summary>Estimates the mean duration before clipping, without drawing from the resident's random stream.</summary>
    internal static double Estimate(double baseline, double patience, string? gesture = null) =>
        Duration(baseline, patience, gesture, 1);

    private static double Duration(double baseline, double patience, string? gesture, double factor)
    {
        // Playground gestures have their own baseline and tighter animation limits.
        var (seconds, minimum, maximum) = gesture switch
        {
            "slide" => (8d, 6d, 12d),
            "swing" => (13d, 9d, 17d),
            _ => (baseline, 3d, 180d)
        };
        return Math.Clamp(seconds * (.7 + .6 * patience) * factor, minimum, maximum);
    }
}
