namespace IsometricTownSimulation.Venues;

/// <summary>
/// Reports the opening hours, current status, and visitor count of a place in town.
/// </summary>
public sealed record PlaceHours(string Id, string PlaceId, double Opens, double Closes, bool Open, int Visitors);
