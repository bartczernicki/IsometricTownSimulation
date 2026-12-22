using IsometricTownSimulation.Geometry;

namespace IsometricTownSimulation.Events.Random;

/// <summary>
/// Tracks a resident's assigned spot in a gathering and whether they have
/// arrived there to take part in the conversation.
/// </summary>
internal sealed class Guest(int id, Point mark)
{
    internal readonly int Id = id;
    internal readonly Point Mark = mark;
    internal bool Arrived;
}
