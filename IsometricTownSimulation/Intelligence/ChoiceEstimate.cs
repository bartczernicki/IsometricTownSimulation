namespace IsometricTownSimulation.Intelligence;

public sealed record ChoiceEstimate(string AffordanceId, string Activity, double Utility, double Probability, string Reason);
