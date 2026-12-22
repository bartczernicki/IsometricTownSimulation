namespace IsometricTownSimulation.Intelligence.Planning;

/// <summary>
/// Represents a possible planning state as flags for location, tools and goal completion.
/// </summary>
[Flags]
internal enum Facts { None = 0, AtSupply = 1, Tools = 2, AtGoal = 4, Complete = 8 }
