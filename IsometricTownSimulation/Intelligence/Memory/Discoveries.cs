namespace IsometricTownSimulation.Intelligence.Memory;

/// <summary>
/// Tracks the places a resident knows. Choices and saved memories use the same ordinal
/// order, so rediscovering a place cannot change which site a seeded draw selects.
/// </summary>
internal sealed class Discoveries
{
    private readonly HashSet<string> ids = new(StringComparer.Ordinal);
    private string[]? ordered;
    internal string[] Ordered => ordered ??= ids.Order(StringComparer.Ordinal).ToArray();
    internal int Count => ids.Count;
    internal bool Contains(string id) => ids.Contains(id);
    internal void Add(string id)
    {
        if (!ids.Add(id)) return;
        // The station door lies just outside the platform's perception radius.
        // Learning the station or its benches also teaches the way to the train.
        if (id is "station" or "station-wait") ids.Add("platform");
        ordered = null;
    }
    internal void Remove(string id) { if (ids.Remove(id)) ordered = null; }
    internal void Clear() { ids.Clear(); ordered = null; }
    internal void UnionWith(IEnumerable<string> others)
    {
        foreach (var id in others) Add(id);
    }
}
