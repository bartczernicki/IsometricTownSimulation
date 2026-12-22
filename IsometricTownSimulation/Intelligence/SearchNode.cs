namespace IsometricTownSimulation.Intelligence;

internal sealed record SearchNode(Facts State, double Cost, List<Operator> Path);
