namespace IsometricTownSimulation.Intelligence.DecisionMaking;

/// <summary>
/// Models semi-Markov activity timing. A resident draws a duration when an activity begins
/// and keeps that duration until completion or interruption.
/// </summary>
internal static class ActivityDuration
{
    /// <summary>Samples a lognormal duration in simulation seconds, scaled by the resident's patience.</summary>
    /// <param name="random">Resident's random stream, advanced by two draws.</param>
    /// <param name="baseline">Activity's baseline duration in simulation seconds.</param>
    /// <param name="patience">Resident trait that scales the duration.</param>
    /// <param name="gesture">Optional playground gesture that substitutes its own timing limits.</param>
    /// <returns>Sampled duration in simulation seconds, bounded by the activity's timing limits.</returns>
    internal static double Sample(SeededRandom random, double baseline, double patience, string? gesture = null)
    {
        // Box–Muller consumes two draws in this order to keep seeded replays reproducible.
        var u = Math.Max(1e-12, random.Next());
        var normal = Math.Sqrt(-2 * Math.Log(u)) * Math.Cos(2 * Math.PI * random.Next());
        return Duration(baseline, patience, gesture, Math.Exp(normal * .3 - .045));
    }

    /// <summary>Estimates the mean duration before clipping, without drawing from the resident's random stream.</summary>
    /// <param name="baseline">Activity's baseline duration in simulation seconds.</param>
    /// <param name="patience">Resident trait that scales the duration.</param>
    /// <param name="gesture">Optional playground gesture that substitutes its own timing limits.</param>
    /// <returns>Duration in simulation seconds with the mean multiplier and timing limits applied.</returns>
    internal static double Estimate(double baseline, double patience, string? gesture = null) =>
        Duration(baseline, patience, gesture, 1);

    /// <summary>
    /// Scales a baseline by patience and the supplied multiplier, using shorter timing windows for playground
    /// equipment.
    /// </summary>
    /// <param name="baseline">Default activity length in simulation seconds.</param>
    /// <param name="patience">Trait controlling how long the resident stays.</param>
    /// <param name="gesture">Optional gesture identifying a slide or swing ride.</param>
    /// <param name="factor">Sampled lognormal multiplier, or one for the estimate.</param>
    /// <returns>Duration in simulation seconds after applying the gesture's bounds.</returns>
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
