namespace IsometricTownSimulation.Animals;

/// <summary>
/// Describes the dog’s position, facing, motion, and current animation in a snapshot.
/// </summary>
public sealed record DogPose(double X, double Z, double Yaw, string Action, double Progress, double Distance);
