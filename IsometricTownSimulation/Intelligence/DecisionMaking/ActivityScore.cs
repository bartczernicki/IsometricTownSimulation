namespace IsometricTownSimulation.Intelligence.DecisionMaking;

/// <summary>
/// Holds the score in the world's temporary buffer until softmax has a probability.
/// Only the finished estimate is allocated and shared with the inspector and history.
/// </summary>
internal readonly record struct ActivityScore(string AffordanceId, string Activity, double Utility,
    string Reason, double Distance, UtilityBreakdown Breakdown)
{
    internal ChoiceEstimate WithProbability(double probability) =>
        new(AffordanceId, Activity, Utility, probability, Reason) { Distance = this.Distance, UtilityBreakdown = Breakdown };
}
