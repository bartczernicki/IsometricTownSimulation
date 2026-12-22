using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Residents;

namespace IsometricTownSimulation.Animals;

/// <summary>
/// Tracks the dog’s movement, current action, and scent stops while walking with its owner.
/// </summary>
internal sealed class DogCompanion(Resident owner)
{
    public Point Position = owner.Position;
    public double Yaw = owner.Yaw, Distance, Age;
    public string Action = "idle";
    public Point? Scent;
    public Point Stand;
}
