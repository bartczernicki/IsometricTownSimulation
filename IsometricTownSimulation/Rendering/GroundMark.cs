namespace IsometricTownSimulation.Rendering;

/// <summary>
/// Identifies a temporary mark on the pavement and its remaining opacity.
/// </summary>
public sealed record GroundMark(int Id, double X, double Z, double Opacity);
