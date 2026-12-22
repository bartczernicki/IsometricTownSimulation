namespace IsometricTownSimulation.Activities;

/// <summary>
/// Places a resident’s current gesture or activity in the scene and reports its animation progress.
/// </summary>
public sealed record ActivityPose(string Id, string Kind, double X, double Z, double Yaw, double Progress, double Height = .43);
