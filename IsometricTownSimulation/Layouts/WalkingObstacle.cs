namespace IsometricTownSimulation.Layouts;

/// <summary>Ground occupied by a solid prop or wall. A zero half-depth denotes a circle with radius HalfWidth.</summary>
public sealed record WalkingObstacle(string Id, double X, double Z, double HalfWidth, double HalfDepth);
