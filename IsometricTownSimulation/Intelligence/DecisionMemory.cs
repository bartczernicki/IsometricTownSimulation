namespace IsometricTownSimulation.Intelligence;

public sealed record DecisionMemory(string SelectedAffordanceId, string Activity, double Utility, double Probability,
    string Reason, IReadOnlyList<ChoiceEstimate> Candidates);
