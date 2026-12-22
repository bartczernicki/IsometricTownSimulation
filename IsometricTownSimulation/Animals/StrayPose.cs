namespace IsometricTownSimulation.Animals;

/// <summary>
/// Describes one stray animal’s location, facing, and action in the wash yard.
/// </summary>
public sealed record StrayPose(int Id, string Kind, double X, double Z, double Yaw, string Action, double Progress);
