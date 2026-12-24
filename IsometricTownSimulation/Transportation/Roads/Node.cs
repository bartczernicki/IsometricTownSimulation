using IsometricTownSimulation.Geometry;

namespace IsometricTownSimulation.Transportation.Roads;

/// <summary>
/// Marks a point in the street or walking network and the neighboring points reachable from it.
/// </summary>
internal sealed class Node(int id, Point position, bool entrance = false)
{
    public int Id { get; } = id;
    public Point Position { get; set; } = position;
    public bool Entrance { get; } = entrance;
    public bool Mailbox { get; init; }
    public Point Outward { get; init; }
    public double MailYaw => Math.Atan2(-Outward.X, -Outward.Z);
    public List<int> Edges { get; } = [];
}
