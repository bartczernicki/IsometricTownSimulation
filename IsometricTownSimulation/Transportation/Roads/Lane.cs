using IsometricTownSimulation.Geometry;

namespace IsometricTownSimulation.Transportation.Roads;

/// <summary>
/// Connects two street nodes in one direction and records the heading and length of that road segment.
/// </summary>
internal sealed record Lane(int Id, int From, int To, Point Direction, double Length);
