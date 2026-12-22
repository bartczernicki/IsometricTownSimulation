namespace IsometricTownSimulation.Transportation.Vehicles;

/// <summary>
/// Describes a fire engine’s position, movement, duty, and door opening in a simulation snapshot.
/// </summary>
public sealed record EnginePose(double X, double Z, double Yaw, double Velocity, string Duty, double Door);
