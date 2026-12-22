namespace IsometricTownSimulation.Geometry;

/// <summary>
/// Represents an oriented vehicle footprint for clearance and collision checks.
/// </summary>
internal readonly record struct BodyHull(Point Center, Point Forward, Point Side, double Length, double Width);
