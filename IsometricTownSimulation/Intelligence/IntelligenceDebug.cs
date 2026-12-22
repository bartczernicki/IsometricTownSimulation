namespace IsometricTownSimulation.Intelligence;

public sealed record IntelligenceDebug(string Mode, IReadOnlyList<DebugPoint> Points, IReadOnlyList<DebugLink> Links,
    IReadOnlyList<string> Notes);
