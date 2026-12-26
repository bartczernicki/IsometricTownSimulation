namespace IsometricTownSimulation.Intelligence.DecisionMaking;

/// <summary>
/// Holds the utility used to compare goals. Build explanations only for
/// probability estimates that can be sampled, inspected or remembered.
/// </summary>
internal readonly record struct ActivityScore(string AffordanceId, string Activity, double Utility,
    double Distance, UtilityBreakdown Breakdown, double Importance, bool Learned)
{
    internal ChoiceEstimate WithProbability(double probability)
    {
        var reason = $"distance {Distance:F1}; schedule {Importance:F2}; learned {Learned}";
        return new(AffordanceId, Activity, Utility, probability, reason) { Distance = this.Distance, UtilityBreakdown = Breakdown };
    }
}
