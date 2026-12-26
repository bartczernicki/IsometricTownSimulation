using IsometricTownSimulation.Events.Scheduled;
using IsometricTownSimulation.Intelligence.Memory;
using IsometricTownSimulation.Intelligence.Motivation;

namespace IsometricTownSimulation.Intelligence.DecisionMaking;

/// <summary>
/// Scores eligible destinations for one resident at a particular time. Each estimate includes
/// the factors displayed by the inspector. Evaluation never samples the resident's random stream.
/// </summary>
internal readonly struct ActivityEvaluation(Personality personality, NeedState needs, List<ScheduleEntry> schedule,
    MemoryRetention memory, double hour, double sociability, bool raining, bool expanded, double elapsed, bool carrying)
{
    /// <summary>
    /// Combines activity utility with the resident's schedule, destination conditions and the time cost of
    /// discretionary travel.
    /// </summary>
    /// <param name="site">Eligible destination to evaluate.</param>
    /// <param name="distance">Straight-line distance in world units.</param>
    /// <param name="preference">Resident's learned preference for this activity.</param>
    /// <param name="travelSeconds">Estimated travel time in simulation seconds. Zero skips the extra time penalty.</param>
    /// <param name="familiarity">Remembered visits already counted for the recall check, if available.</param>
    /// <returns>The utility score and its contributing factors before probability normalization.</returns>
    internal ActivityScore Estimate(SemanticAffordance site, double distance, double preference,
        double travelSeconds = 0, double? familiarity = null)
    {
        var importance = 0d;
        foreach (var entry in schedule)
            if (entry.AppliesTo(site.Activity, hour)) importance += entry.Importance;

        var utility = DecisionPolicy.UtilityCore(personality, in needs, site.Activity, distance,
            preference, importance, raining, familiarity ?? memory.Familiarity(site.Id), sociability, out var terms);
        if (raining && !site.Indoor) utility += terms.Weather(-.8 * (1 + personality.Neuroticism));
        if (site.Activity == "assist") utility += terms.Assistance(1.2);
        if (site.Id == "platform") utility += terms.Destination(PlatformAdjustment(distance));
        else if (expanded) utility += SiteAdjustment(site, distance, ref terms);
        // A discretionary visit across town costs time that could be spent on the activity.
        // Leave short local trips and necessary errands at their original distance cost.
        if (travelSeconds > 25 && CommitmentPolicy.Classify(DecisionType.ProbabilisticChoice,
            site.Activity, site.Id, in needs) == DecisionPriority.Flexible)
            utility += terms.TravelCost(-.03 * (travelSeconds - 25));
        return new(site.Id, site.Activity, utility, distance, terms.ToBreakdown(), importance, memory.Discovered.Contains(site.Id));
    }

    /// <summary>
    /// Scores the time left to visit the platform after a typical walk and two seconds to settle.
    /// The train follows elapsed simulation time even when the town clock is held.
    /// </summary>
    /// <param name="distance">Straight-line distance to the platform in world units.</param>
    /// <returns>A utility adjustment from -6 to 2.4, negative when the visit would miss departure.</returns>
    private double PlatformAdjustment(double distance)
    {
        const double walkingPace = .85;
        var visitTime = Train.CurrentDeparture(elapsed) - elapsed - distance / walkingPace - 2;
        return Math.Clamp(visitTime * .3, -6, 2.4);
    }

    /// <summary>
    /// Scores neighborhood-specific benefits and the cost of tying up scarce seats during long walks.
    /// </summary>
    /// <param name="a">Destination being scored.</param>
    /// <param name="distance">Distance to the destination in world units.</param>
    /// <param name="terms">Running breakdown updated with the applied adjustments.</param>
    /// <returns>Net change to the candidate's utility.</returns>
    private double SiteAdjustment(SemanticAffordance a, double distance, ref UtilityContributions terms)
    {
        // Don't tie up a seat for a cross-town journey if someone already nearby could use it.
        var walkCost = Math.Max(0, distance - 32) * .075;
        if (a.Id == "newsstand" && distance < 28 && !raining && !carrying)
            return terms.Destination(1.2) + terms.Personality(personality.Openness);
        if (a.Id is "catch" or "hopscotch")
            return terms.Destination(hour >= 15 || hour < 9 ? 2.05 : .55) + terms.Stimulation(1.6 * needs.Stimulation) +
                terms.Destination(a.Slots.Count > 0 ? 1.5 : 0) + terms.TravelCost(-walkCost);
        if (a.Id == "play")
            return terms.Destination(hour >= 15 || hour < 9 ? 2.3 : .8) + terms.Stimulation(1.6 * needs.Stimulation) +
                terms.TravelCost(-walkCost);
        if (a.Id == "station-wait")
        {
            var nearby = distance < 28;
            var approaching = Train.NextArrival(elapsed) - elapsed <= 45;
            var waiting = Train.AtPlatform(elapsed) ? 0 : nearby && approaching ? 1.9 : .7;
            return terms.Destination(1.1 + (nearby ? 1.2 : 0) + waiting) + terms.TravelCost(-walkCost);
        }
        if (a.Id == "cafe") return terms.Hunger(1.7 * needs.Hunger) + terms.TravelCost(-walkCost);
        if (a.Id == "hall") return terms.TravelCost(-walkCost);
        if (a.Id.StartsWith("bed-", StringComparison.Ordinal))
            return terms.Fatigue(needs.Fatigue * (distance < 35 ? 1.9 : 1.25)) +
                   terms.Destination(hour is >= 5 and < 12 && needs.Fatigue < .7 ? -2.4 : 0);
        if (!raining && a.Id.StartsWith("bench-", StringComparison.Ordinal))
            return carrying ? terms.Destination(3.5) : terms.Destination(.65) + terms.TravelCost(-walkCost);
        return 0;
    }
}
