namespace IsometricTownSimulation.Intelligence.DecisionMaking;

/// <summary>
/// Accumulates one candidate's weighted terms during scoring. Each method returns the
/// original term so the score keeps its exact evaluation order even when multiple
/// terms contribute to the same row in the inspector.
/// </summary>
internal struct UtilityContributions
{
    private double hunger, fatigue, social, stimulation, safety, comfort, workObligation;
    private double personality, schedule, preference, familiarity, travelCost, weather, assistance, destination;

    internal double Hunger(double points) => Add(ref hunger, points);
    internal double Fatigue(double points) => Add(ref fatigue, points);
    internal double Stimulation(double points) => Add(ref stimulation, points);
    internal double Safety(double points) => Add(ref safety, points);
    internal double Comfort(double points) => Add(ref comfort, points);
    internal double WorkObligation(double points) => Add(ref workObligation, points);
    internal double Personality(double points) => Add(ref personality, points);
    internal double Schedule(double points) => Add(ref schedule, points);
    internal double Preference(double points) => Add(ref preference, points);
    internal double Familiarity(double points) => Add(ref familiarity, points);
    internal double TravelCost(double points) => Add(ref travelCost, points);
    internal double Weather(double points) => Add(ref weather, points);
    internal double Assistance(double points) => Add(ref assistance, points);
    internal double Destination(double points) => Add(ref destination, points);

    /// <summary>
    /// Applies sociability to the combined social score while recording separate need and personality terms.
    /// </summary>
    /// <param name="need">Weighted contribution of the resident’s need for company.</param>
    /// <param name="extraversion">Weighted contribution of extraversion.</param>
    /// <param name="agreeableness">Weighted contribution of agreeableness.</param>
    /// <param name="sociability">Town-wide multiplier applied to the sum of all three terms.</param>
    /// <returns>The total social contribution to the activity’s utility.</returns>
    internal double Socialize(double need, double extraversion, double agreeableness, double sociability)
    {
        social += sociability * need;
        personality += sociability * (extraversion + agreeableness);
        return sociability * (need + extraversion + agreeableness);
    }

    private static double Add(ref double factor, double points)
    {
        factor += points;
        return points;
    }

    internal readonly UtilityBreakdown ToBreakdown() => new()
    {
        Hunger = hunger, Fatigue = fatigue, Social = social, Stimulation = stimulation,
        Safety = safety, Comfort = comfort, WorkObligation = workObligation, Personality = personality,
        Schedule = schedule, Preference = preference, Familiarity = familiarity, TravelCost = travelCost,
        Weather = weather, Assistance = assistance, Destination = destination
    };
}
