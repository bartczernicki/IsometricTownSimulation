namespace IsometricTownSimulation.Intelligence;

public sealed partial class SemanticAffordance
{
    // A retained view follows arrivals and departures. An individual reservation
    // read from that view keeps the expiry it had when it was read.
    private sealed class ReservationView(List<ReservationSlot> slots) : IReadOnlyList<Reservation>
    {
        public int Count => slots.Count;
        public Reservation this[int index] => slots[index].Snapshot();
        public IEnumerator<Reservation> GetEnumerator()
        {
            foreach (var slot in slots) yield return slot.Snapshot();
        }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
