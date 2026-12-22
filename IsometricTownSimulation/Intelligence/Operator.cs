namespace IsometricTownSimulation.Intelligence;

internal sealed record Operator(string Name, string Target, Facts Requires, Facts Adds, Facts Removes, double Cost);
