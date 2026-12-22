namespace IsometricTownSimulation.Housing;

/// <summary>
/// Describes one resident’s room, including occupancy, lighting, and whether the resident is asleep.
/// </summary>
public sealed record ApartmentPose(string PlaceId, int Unit, bool Occupied, bool Sleeping, bool Lit, int ResidentId);
