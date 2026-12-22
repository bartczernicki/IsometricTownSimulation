namespace IsometricTownSimulation.Diagnostics;

/// <summary>
/// Groups the lines and markers for the selected developer lens.
/// </summary>
public sealed record DebugView(string Mode, DebugLine[] Lines, DebugMarker[] Markers);
