namespace IsometricTownSimulation.Transportation.Rail;

/// <summary>
/// Reports the train’s position, speed, visibility, and current phase to the renderer.
/// </summary>
public sealed record TrainPose(double X, double Velocity, bool Visible, string State);
