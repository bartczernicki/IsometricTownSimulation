namespace IsometricTownSimulation.Transportation.Roads;

/// <summary>
/// Marks a junction along a route, including where the vehicle reaches it and clears the crossing.
/// </summary>
internal sealed record Stop(int Node, double Distance, bool EastWest = false, double? ExitDistance = null);
