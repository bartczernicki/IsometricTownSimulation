namespace IsometricTownSimulation.Intelligence;

/// <summary>
/// Represents an event in the town, such as a vehicle breakdown, rain shower, or gathering.
/// </summary>
/// <remarks>
/// The event records its location and uses elapsed simulation seconds for
/// <see cref="Started"/> and <see cref="Expires"/>. Residents can learn about it by
/// witnessing it or hearing about it from others. <see cref="KnownBy"/> counts the residents
/// who currently retain that information. When the event ends or expires, the world sets
/// <see cref="Resolved"/> and records the outcome in <see cref="Resolution"/>.
/// </remarks>
public sealed class TownEvent
{
    public required string Id { get; init; }
    public required string Kind { get; init; }
    public required string Title { get; init; }
    public double X { get; init; }
    public double Z { get; init; }
    public double Started { get; init; }
    public double Expires { get; init; }
    public int? TargetId { get; init; }
    internal bool IsFallenCargo { get; init; }
    public bool Resolved { get; internal set; }
    public int KnownBy { get; internal set; }
    public string Resolution { get; internal set; } = "";
}
