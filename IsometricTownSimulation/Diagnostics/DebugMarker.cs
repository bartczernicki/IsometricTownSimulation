namespace IsometricTownSimulation.Diagnostics;

/// <summary>
/// Highlights a location or area in the developer lens and links it to its subject.
/// </summary>
public sealed record DebugMarker(double X, double Z, double Radius, string Color, string Label,
    string Kind, string Subject = "", double Width = 0, double Depth = 0);
