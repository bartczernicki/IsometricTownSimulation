namespace IsometricTownSimulation.Transportation.Roads;

internal sealed partial class Route
{
    /// <summary>
    /// Enumerates the route segments covered between two travel distances without copying them.
    /// </summary>
    public readonly partial struct RunRange(Route route, int first, double start, double end)
    {
        public Enumerator GetEnumerator() => new(route, first, start, end);
    }
}
