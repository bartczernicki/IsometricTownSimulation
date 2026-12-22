namespace IsometricTownSimulation.Intelligence.Planning;

/// <summary>
/// Records a candidate state, the actions that led to it and their total cost.
/// </summary>
internal sealed record SearchNode(Facts State, double Cost, List<Operator> Path);
