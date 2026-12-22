using IsometricTownSimulation.Intelligence.Perception;

namespace IsometricTownSimulation.Intelligence;

public static class Crowding
{
    // The helper wire format is one X, Z, flags triple per resident ID.
    internal const int Stride = 3;

    public static int[] Calculate(IReadOnlyList<AgentObservation> agents, int start, int end)
    {
        ArgumentNullException.ThrowIfNull(agents);
        if (start < 0 || end < start || end > agents.Count) throw new ArgumentOutOfRangeException(nameof(start));
        return Calculate(Pack(agents), start, end);
    }

    public static double[] Pack(IReadOnlyList<AgentObservation> agents)
    {
        var data = new double[agents.Count * Stride];
        for (var i = 0; i < agents.Count; i++)
            Write(data, i * Stride, AgentSample.From(agents[i]));
        return data;
    }

    // The worker reuses this array across changes in population. Overwrite
    // every triple, including inactive residents, so counts stay aligned with
    // resident IDs and the previous tick's active flags cannot leak through.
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
