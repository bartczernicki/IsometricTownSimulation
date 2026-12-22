using IsometricTownSimulation.Intelligence.Memory;
using IsometricTownSimulation.Intelligence.Motivation;

namespace IsometricTownSimulation.Intelligence.DecisionMaking;

/// <summary>
/// Scores eligible destinations for one resident at a particular time. Each estimate includes
/// the factors displayed by the inspector. Evaluation never samples the resident's random stream.
/// </summary>
internal readonly struct ActivityEvaluation(Personality personality, NeedState needs, List<ScheduleEntry> schedule,
    MemoryRetention memory, double hour, double sociability, bool raining, bool expanded, bool atPlatform, bool carrying)
{
    internal ChoiceEstimate Estimate(SemanticAffordance site, double distance, double preference)
    {
        var importance = 0d;
        foreach (var entry in schedule)
            if (entry.AppliesTo(site.Activity, hour)) importance += entry.Importance;

        var utility = DecisionPolicy.UtilityCore(personality, in needs, site.Activity, distance,
            preference, importance, raining, memory.Familiarity(site.Id), sociability);
        if (raining && !site.Indoor) utility -= .8 * (1 + personality.Neuroticism);
        if (site.Activity == "assist") utility += 1.2;
        if (expanded) utility += SiteAdjustment(site, distance);
        return new(site.Id, site.Activity, utility, 0,
            $"distance {distance:F1}; schedule {importance:F2}; learned {memory.Discovered.Contains(site.Id)}");
    }

    private double SiteAdjustment(SemanticAffordance a, double distance)
    {
        // Don't tie up a seat for a cross-town journey if someone already nearby could use it.
        var walkCost = Math.Max(0, distance - 32) * .075;
        if (a.Id == "newsstand" && distance < 28 && !raining && !carrying)
            return 1.2 + personality.Openness;
        if (a.Id is "catch" or "hopscotch")
            return (hour >= 15 || hour < 9 ? 2.05 : .55) + 1.6 * needs.Stimulation +
                (a.Slots.Count > 0 ? 1.5 : 0) - walkCost;
        if (a.Id == "play")
            return (hour >= 15 || hour < 9 ? 2.3 : .8) + 1.6 * needs.Stimulation - walkCost;
        if (a.Id == "station-wait")
            return 1.1 + (distance < 28 ? 1.2 : 0) + (atPlatform ? 0 : .7) - walkCost;
        if (a.Id == "cafe") return 1.7 * needs.Hunger - walkCost;
        if (a.Id == "hall") return -walkCost;
        if (a.Id.StartsWith("bed-", StringComparison.Ordinal))
            return needs.Fatigue * (distance < 35 ? 1.9 : 1.25) -
                    (hour is >= 5 and < 12 && needs.Fatigue < .7 ? 2.4 : 0);
        if (!raining && a.Id.StartsWith("bench-", StringComparison.Ordinal))
            return carrying ? 3.5 : .65 - walkCost;
        return 0;
    }
}
