namespace IsometricTownSimulation.Intelligence.DecisionMaking;

/// <summary>
/// Estimates the next voluntary choice after the current plan succeeds. Candidates are ranked
/// by probability and include the entire distribution. A known obligation is shown separately.
/// A missing estimate has no candidates and explains what is still unknown.
/// </summary>
public sealed record DecisionForecast(IReadOnlyList<ForecastCandidate> Candidates, string Explanation,
    string? Obligation, long? DecisionId);
