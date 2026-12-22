namespace IsometricTownSimulation.Diagnostics;

/// <summary>
/// Connects two points in the developer lens. Subject IDs match the story registry.
/// The optional path holds intermediate X and Z pairs, leaving the endpoint available for goal checks.
/// </summary>
public sealed record DebugLine(double X1, double Z1, double X2, double Z2, string Color, string Label,
    string Kind, string Subject = "", string Related = "", double[]? Path = null);
