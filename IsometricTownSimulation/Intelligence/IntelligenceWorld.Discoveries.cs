namespace IsometricTownSimulation.Intelligence;

public sealed partial class IntelligenceWorld
{
    // Most perception passes rediscover the same places. Only a real change in
    // membership needs a fresh ordinal sort for the next choice or memory export.
    private sealed class Discoveries
    {
        private readonly HashSet<string> ids = new(StringComparer.Ordinal);
        private string[]? ordered;
        public string[] Ordered => ordered ??= ids.Order(StringComparer.Ordinal).ToArray();
        public int Count => ids.Count;
        public bool Contains(string id) => ids.Contains(id);
        public void Add(string id) { if (ids.Add(id)) ordered = null; }
        public void Remove(string id) { if (ids.Remove(id)) ordered = null; }
        public void Clear() { ids.Clear(); ordered = null; }
        public void UnionWith(IEnumerable<string> others)
        {
            foreach (var id in others) Add(id);
        }
    }
}
