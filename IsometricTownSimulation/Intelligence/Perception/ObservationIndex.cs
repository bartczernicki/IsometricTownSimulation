using System.Runtime.InteropServices;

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
    public ReadOnlySpan<T> Samples => CollectionsMarshal.AsSpan(values);

    /// <summary>Copies a complete frame in ID order without retaining the host's mutable buffer.</summary>
    public void ReplaceOrdered(ReadOnlySpan<T> samples)
    {
        if (values.Count != samples.Length) CollectionsMarshal.SetCount(values, samples.Length);
        samples.CopyTo(CollectionsMarshal.AsSpan(values));
        for (int id = 0; id < samples.Length; ++id) positions[id] = id + 1;
    }

    /// <summary>Starts a new observation pass by removing samples and resetting the ID lookup.</summary>
    public void Clear()
    {
        Array.Clear(positions);
        values.Clear();
    }

    /// <summary>
    /// Stores a validated sample. A repeated ID replaces the previous value without changing
    /// its position in the observation order for this step.
    /// </summary>
    /// <param name="id">Zero-based entity ID within the capacity of this index.</param>
    /// <param name="sample">Latest observation for this entity.</param>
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

    /// <summary>Looks up the latest observation of an entity in the current step.</summary>
    /// <param name="id">Resident or vehicle ID to look up.</param>
    /// <param name="sample">Receives the observation when found, otherwise the default value for the sample type.</param>
    /// <returns>True if the ID is within capacity and has been observed since the last clear.</returns>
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
