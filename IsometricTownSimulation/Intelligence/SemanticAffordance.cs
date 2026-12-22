namespace IsometricTownSimulation.Intelligence;

public sealed partial class SemanticAffordance
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string PlaceId { get; init; }
    public required string Activity { get; init; }
    public double X { get; internal set; }
    public double Z { get; internal set; }
    public int Capacity { get; init; }
    public int Occupancy { get; internal set; }
    public bool Available { get; internal set; } = true;
    public double Duration { get; init; }
    public string Preconditions { get; init; } = "";
    public string Effects { get; init; } = "";
    public NeedDelta NeedDeltas { get; init; } = new();
    public bool UsesActivityDefaultEffects { get; init; }
    public double Opens { get; init; }
    public double Closes { get; init; } = 24;
    public bool Indoor { get; init; }
    public int? ResidentId { get; init; }
    public string? EventId { get; init; }
    public bool Enabled { get; internal set; } = true;
    internal List<ReservationSlot> Slots { get; } = [];
    // Most destinations are never inspected. Create the read-only wrapper
    // on first access and keep it attached to the same list across renewals.
    private ReservationView? reservationView;
    public IReadOnlyList<Reservation> Reservations => reservationView ??= new(Slots);
}
