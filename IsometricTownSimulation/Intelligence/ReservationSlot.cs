namespace IsometricTownSimulation.Intelligence;

// The engine renews these every tick. Store them inline and copy to immutable
// public records only when a caller inspects a reservation or saves the town.
internal readonly record struct ReservationSlot(int ResidentId, double Until)
{
    public Reservation Snapshot() => new(ResidentId, Until);
}
