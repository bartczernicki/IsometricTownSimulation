namespace IsometricTownSimulation.Intelligence.Memory;

/// <summary>
/// Spreads news between residents and keeps each town event's audience count in sync
/// as residents witness incidents, hear more reliable accounts or forget old news.
/// </summary>
internal sealed class KnowledgeSharing(IReadOnlyDictionary<string, TownEvent> eventsById)
{
    internal const int InformationLimit = 32;
    private readonly List<string> expired = [];

    internal void Share(ResidentIdentity speaker, MemoryRetention source, MemoryRetention recipient, double now)
    {
        // Resolved news remains in memory but must not displace active stories.
        var shared = 0;
        foreach (var info in source.Information.Values.OrderByDescending(i => i.Confidence))
        {
            if (!eventsById.TryGetValue(info.EventId, out var incident) || incident.Resolved) continue;
            Learn(recipient, incident, now, speaker, info.Confidence * .9);
            if (++shared == 3) break;
        }
    }

    internal void Witness(MemoryRetention memory, TownEvent incident, double now) =>
        Learn(memory, incident, now, null, 1);

    private void Learn(MemoryRetention memory, TownEvent incident, double now, ResidentIdentity? source, double confidence)
    {
        var information = memory.Information;
        if (information.TryGetValue(incident.Id, out var existing) && existing.Confidence >= confidence) return;
        if (existing is null) incident.KnownBy++;
        information[incident.Id] = new(incident.Id, now, source?.Id, confidence);
        if (information.Count > InformationLimit)
            Forget(memory, information.Values.MinBy(i => i.Learned)!.EventId);
        // Train news points to the actual platform. A second, temporary destination
        // would compete for the same trip without respecting the platform's capacity.
        memory.Discovered.Add(incident.Kind == "train" ? "platform" : "respond-" + incident.Id);
        var text = source is null ? $"Witnessed {incident.Title}." : $"{source.Name} told me: {incident.Title}.";
        memory.Remember(now, "information", text, source?.Id, incident.Id, confidence * .8);
    }

    internal void Expire(MemoryRetention memory, double now)
    {
        expired.Clear();
        foreach (var (id, info) in memory.Information)
            if (now - info.Learned > 1200 || !eventsById.ContainsKey(id)) expired.Add(id);
        foreach (var id in expired)
        {
            Forget(memory, id);
            memory.Discovered.Remove("respond-" + id);
        }
    }

    private void Forget(MemoryRetention memory, string id)
    {
        if (memory.Information.Remove(id) && eventsById.TryGetValue(id, out var incident))
            incident.KnownBy--;
    }
}
