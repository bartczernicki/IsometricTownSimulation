namespace IsometricTownSimulation.Events;

/// <summary>
/// Summarizes a bulletin entry, its location, the residents who know about it, and its resolution.
/// </summary>
public sealed record SocietyIncident(
    string Id,
    string Kind,
    int? TargetId,
    bool Resolved,
    string Resolution,
    double Started,
    double Expires,
    string Title = "",
    double X = 0,
    double Z = 0,
    int KnownBy = 0);
