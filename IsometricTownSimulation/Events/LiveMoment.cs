namespace IsometricTownSimulation.Events;

/// <summary>
/// Identifies a live scene and its location. When a viewer visits, the camera follows the current
/// position of the selected person or car, using the scene location as a fallback.
/// </summary>
public sealed record LiveMoment(string Id, string Kind, string Title, double X, double Z,
    int? Car = null, int? Person = null, int? Partner = null);
