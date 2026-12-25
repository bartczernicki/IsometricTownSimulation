using IsometricTownSimulation.Intelligence.Perception;

namespace IsometricTownSimulation.Intelligence;

public static class Crowding
{
    // The helper wire format is one X, Z, flags triple per resident ID.
    internal const int Stride = 3;

    /// <summary>
    /// Counts nearby pedestrians for a batch of residents using observations from the whole town.
    /// </summary>
    /// <param name="agents">Observations in resident ID order.</param>
    /// <param name="start">First resident index to include.</param>
    /// <param name="end">Exclusive upper bound of the requested resident range.</param>
    /// <returns>Counts in batch order, capped at nine. Outdoor pedestrians count themselves, and riders count only nearby pedestrians.</returns>
    /// <exception cref="ArgumentNullException">The observation list is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The batch bounds fall outside the list or are reversed.</exception>
    /// <exception cref="ArgumentException">A coordinate or flag value is invalid.</exception>
    public static int[] Calculate(IReadOnlyList<AgentObservation> agents, int start, int end)
    {
        ArgumentNullException.ThrowIfNull(agents);
        if (start < 0 || end < start || end > agents.Count) throw new ArgumentOutOfRangeException(nameof(start));
        return Calculate(Pack(agents), start, end);
    }

    /// <summary>Encodes the observations in the format used by the crowding workers.</summary>
    /// <param name="agents">Observations in resident ID order, including inactive residents.</param>
    /// <returns>One X, Z and flags triple per observation. The flags encode activity, indoor status and vehicle occupancy.</returns>
    public static double[] Pack(IReadOnlyList<AgentObservation> agents)
    {
        var data = new double[agents.Count * Stride];
        for (var i = 0; i < agents.Count; i++)
            Write(data, i * Stride, AgentSample.From(agents[i]));
        return data;
    }

    /// <summary>
    /// Overwrites every entry in the worker's reusable buffer so inactive residents keep their
    /// positions in the array and stale activity flags cannot affect the next count.
    /// </summary>
    /// <param name="agents">Value samples in resident ID order.</param>
    /// <param name="destination">Storage for exactly three doubles per sample, holding X, Z and state flags.</param>
    /// <exception cref="ArgumentException">The destination length does not match the sample count.</exception>
    internal static void Pack(ReadOnlySpan<AgentSample> agents, Span<double> destination)
    {
        if (destination.Length != agents.Length * Stride) throw new ArgumentException("Expected one triple per resident.", nameof(destination));
        for (var i = 0; i < agents.Length; i++)
            Write(destination, i * Stride, in agents[i]);
    }

    private static void Write(Span<double> data, int offset, in AgentSample agent)
    {
        data[offset] = agent.X;
        data[offset + 1] = agent.Z;
        data[offset + 2] = (agent.Active ? 1 : 0) | (agent.Inside ? 2 : 0) | (agent.VehicleId.HasValue ? 4 : 0);
    }

    /// <summary>
    /// Indexes packed outdoor pedestrians and counts those within four world units of each requested
    /// resident.
    /// </summary>
    /// <param name="agents">X, Z and flags triples for all residents, including those outside the batch.</param>
    /// <param name="start">First resident index to include.</param>
    /// <param name="end">Exclusive upper bound of the requested resident range.</param>
    /// <returns>Counts in batch order, capped at nine. Outdoor pedestrians count themselves, and riders count only nearby pedestrians.</returns>
    /// <exception cref="ArgumentNullException">The observation array is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The batch bounds are invalid or the data contains an incomplete triple.</exception>
    /// <exception cref="ArgumentException">A coordinate or flag value is invalid.</exception>
    public static int[] Calculate(double[] agents, int start, int end)
    {
        ArgumentNullException.ThrowIfNull(agents);
        if (agents.Length % Stride != 0 || start < 0 || end < start || end > agents.Length / Stride)
            throw new ArgumentOutOfRangeException(nameof(start), "Crowding data must contain complete coordinate/flag triples and valid batch bounds.");
        const double cell = 8;
        const double coordinateLimit = (int.MaxValue - 2d) * cell;
        var cells = new Dictionary<(int X, int Z), List<int>>();
        for (var i = 0; i < agents.Length; i += Stride)
        {
            if (!double.IsFinite(agents[i]) || !double.IsFinite(agents[i + 1]) ||
                Math.Abs(agents[i]) > coordinateLimit || Math.Abs(agents[i + 1]) > coordinateLimit ||
                agents[i + 2] is < 0 or > 7 || agents[i + 2] != Math.Truncate(agents[i + 2]))
                throw new ArgumentException("Crowding coordinates and flags must be finite and valid.", nameof(agents));
            if (agents[i + 2] != 1) continue;
            var key = ((int)Math.Floor(agents[i] / cell), (int)Math.Floor(agents[i + 1] / cell));
            if (!cells.TryGetValue(key, out var items)) cells[key] = items = [];
            items.Add(i);
        }
        var counts = new int[end - start];
        for (var i = start; i < end; i++)
        {
            var offset = i * Stride;
            if (((int)agents[offset + 2] & 3) != 1) continue;
            var x = agents[offset]; var z = agents[offset + 1]; var count = 0;
            for (var cx = (int)Math.Floor((x - 4) / cell); cx <= Math.Floor((x + 4) / cell) && count < 9; cx++)
                for (var cz = (int)Math.Floor((z - 4) / cell); cz <= Math.Floor((z + 4) / cell) && count < 9; cz++)
                    if (cells.TryGetValue((cx, cz), out var items))
                        foreach (var other in items)
                        {
                            var dx = agents[other] - x; var dz = agents[other + 1] - z;
                            if (dx * dx + dz * dz <= 16 && ++count == 9) break;
                        }
            counts[i - start] = count;
        }
        return counts;
    }
}
