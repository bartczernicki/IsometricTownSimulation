namespace IsometricTownSimulation.Intelligence.DecisionMaking;

/// <summary>A possible destination and its conditional probability at the projected decision time.</summary>
public sealed record ForecastCandidate(string AffordanceId, string DisplayName, string Activity, double Probability);
