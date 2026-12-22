namespace IsometricTownSimulation.Intelligence.Planning;

/// <summary>
/// Describes an action the planner can take, including its target, required facts,
/// changes to the planning state and cost.
/// </summary>
internal sealed record Operator(string Name, string Target, Facts Requires, Facts Adds, Facts Removes, double Cost);
