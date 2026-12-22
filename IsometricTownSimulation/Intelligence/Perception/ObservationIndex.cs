namespace IsometricTownSimulation.Intelligence.Perception;

/// <summary>
/// Looks up observations by resident or vehicle ID while preserving the order
/// in which each ID first appeared during the current step.
/// </summary>
internal sealed class ObservationIndex<T>(int capacity) where T : struct
{
    // IDs are bounded by world capacity. One-based positions leave zero for missing IDs.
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
