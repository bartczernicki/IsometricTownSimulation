namespace IsometricTownSimulation.Intelligence.Social;

/// <summary>
/// Updates one resident's trust and affinity after encounters and as time passes.
/// Each resident remembers up to 32 other people, favoring recent and trusted contacts.
/// </summary>
internal static class RelationshipDynamics
{
    internal const int Capacity = 32;

    /// <summary>Records an encounter from one resident's perspective. Disputes do not count as conversations.</summary>
    /// <param name="relationships">Contact records keyed by the other resident's ID.</param>
    /// <param name="residentId">ID of the resident who owns the records.</param>
    /// <param name="otherId">ID of the neighbor encountered.</param>
    /// <param name="amount">Signed change to both trust and affinity.</param>
    /// <param name="now">Current elapsed simulation time in seconds.</param>
    /// <param name="conversation">Whether to increment the number of completed conversations.</param>
    internal static void Update(Dictionary<int, Relationship> relationships, int residentId, int otherId,
        double amount, double now, bool conversation)
    {
        if (residentId == otherId) return;
        var previous = relationships.GetValueOrDefault(otherId) ?? new(otherId, .15, .1, 0, now);
        relationships[otherId] = previous with
        {
            Trust = Math.Clamp(previous.Trust + amount, 0, 1),
            Affinity = Math.Clamp(previous.Affinity + amount, 0, 1),
            Conversations = previous.Conversations + (conversation ? 1 : 0),
            LastMet = now
        };
        Trim(relationships, now);
    }

    /// <summary>Applies the elapsed time since this resident's last update and removes stale contacts.</summary>
    /// <param name="relationships">Resident's contact records to update in place.</param>
    /// <param name="now">Current elapsed simulation time in seconds.</param>
    /// <param name="delta">Simulation seconds since this resident's previous review.</param>
    /// <param name="ids">Reusable list cleared and filled with contact IDs before records are changed.</param>
    internal static void Decay(Dictionary<int, Relationship> relationships, double now, double delta, List<int> ids)
    {
        var amount = relationships.Count == 0 ? 1 : Math.Exp(-delta / 7200);
        // Reuse the world's key buffer so updates preserve dictionary order without temporary arrays.
        ids.Clear();
        ids.AddRange(relationships.Keys);
        foreach (var id in ids)
        {
            var r = relationships[id];
            relationships[id] = r with { Trust = r.Trust * amount, Affinity = r.Affinity * amount };
            if (now - r.LastMet > 14400) relationships.Remove(id);
        }
        Trim(relationships, now);
    }

    /// <summary>
    /// Evicts contacts with the lowest combined trust and recency scores until the relationship limit is
    /// satisfied.
    /// </summary>
    /// <param name="relationships">Resident's contacts, keyed by the other resident's ID.</param>
    /// <param name="now">Current elapsed simulation seconds used to normalize meeting times.</param>
    private static void Trim(Dictionary<int, Relationship> relationships, double now)
    {
        while (relationships.Count > Capacity)
        {
            var timeScale = Math.Max(1, now);
            var least = relationships.Values.MinBy(r => r.Trust + r.LastMet / timeScale)!;
            relationships.Remove(least.OtherId);
        }
    }
}
