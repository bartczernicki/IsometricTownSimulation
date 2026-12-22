using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Residents;
using IsometricTownSimulation.Transportation.Vehicles;

namespace IsometricTownSimulation.Events.Random;

/// <summary>
/// Captures the pedestrian, vehicle and initial motion at the moment of a
/// crosswalk collision so the simulation can animate the fall and recovery.
/// </summary>
internal sealed record Impact(Resident Person, Car Driver, Point From, Point Direction, double Speed, double Start);
