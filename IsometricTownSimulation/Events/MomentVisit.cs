namespace IsometricTownSimulation.Events;

/// <summary>
/// Describes the story and camera position for a live scene when the viewer chooses to visit it.
/// </summary>
public sealed record MomentVisit(string Kind, string Title, string Detail, double X, double Z,
    bool TownEvent, double? Facing, double? Height = null);
