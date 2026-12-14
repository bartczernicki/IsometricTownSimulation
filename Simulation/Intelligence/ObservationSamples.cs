namespace Americana.Simulation.Intelligence;

// Public observations can outlive a step. The town instead fills arrays of
// values so that moving a resident or car doesn't allocate a new object. The
// brain copies each value before the town reuses its array on the next tick.
internal readonly record struct AgentSample(int Id, double X, double Z, bool Active, bool Moving,
    bool Inside, int? VehicleId, string MotionState)
{
    public static AgentSample From(AgentObservation source) =>
        new(source.Id, source.X, source.Z, source.Active, source.Moving, source.Inside, source.VehicleId, source.MotionState);

    public AgentObservation ToObservation() => new(Id, X, Z, Active, Moving, Inside, VehicleId, MotionState);
}

internal readonly record struct VehicleSample(int Id, int OwnerId, double X, double Z, double Speed,
    bool Active, bool Parked, bool Broken, string State, double Yaw)
{
    public static VehicleSample From(VehicleObservation source) =>
        new(source.Id, source.OwnerId, source.X, source.Z, source.Speed, source.Active,
            source.Parked, source.Broken, source.State, source.Yaw);
}

// IDs are bounded by world capacity, so a direct lookup replaces hashing.
// Store one-based positions to keep zero available for missing observations.
// The values list retains the input order used by perception and debug overlays.
internal sealed class ObservationIndex<T>(int capacity) where T : struct
{
    private readonly int[] positions = new int[capacity];
    private readonly List<T> values = new(capacity);
    public IReadOnlyList<T> Values => values;

    public void Clear()
    {
        Array.Clear(positions);
        values.Clear();
    }

    // Callers validate each sample first. A duplicate replaces its value
    // without moving the ID from its first valid position in this tick.
    public void Set(int id, T sample)
    {
        var position = positions[id];
        if (position == 0)
        {
            values.Add(sample);
            positions[id] = values.Count;
        }
        else values[position - 1] = sample;
    }

    public bool TryGetValue(int id, out T sample)
    {
        if ((uint)id < (uint)positions.Length && positions[id] != 0)
        {
            sample = values[positions[id] - 1];
            return true;
        }
        sample = default;
        return false;
    }
}
