namespace IsometricTownSimulation.Intelligence;

public sealed partial class IntelligenceWorld
{
    // A physical host owns invitations and announces only groups that meet.
    // A standalone mind simulation has no walker controller.
    internal Action<string, double, double, bool>? InviteGathering { get; set; }

    /// <summary>
    /// Asks the host to invite neighbors or announces a gathering directly in a standalone simulation.
    /// </summary>
    /// <param name="title">Description of the proposed gathering.</param>
    /// <param name="x">World X coordinate of the meeting point.</param>
    /// <param name="z">World Z coordinate of the meeting point.</param>
    /// <param name="station">Whether the invitation coincides with a train arrival.</param>
    private void ProposeGathering(string title, double x, double z, bool station = false)
    {
        if (InviteGathering != null) InviteGathering(title, x, z, station);
        else NotifyEvent("gathering", title, x, z, 1 / TownSimulation.TownHoursPerSecond);
    }

    internal TownEvent? AnnounceGathering(string title, double x, double z) =>
        QuietHours || eventFrequency <= 0 || EventSummary.Active >= 16 ? null :
        NotifyEvent("gathering", title, x, z, 1 / TownSimulation.TownHoursPerSecond);

    internal void DisperseGathering(TownEvent incident)
    {
        if (!incident.Resolved) Resolve(incident, "The neighbors went their separate ways.");
    }

    /// <summary>
    /// Shares news and updates relationships between each pair after everyone has spoken.
    /// Each participant remembers the conversation as one experience.
    /// </summary>
    /// <param name="incident">Gathering to associate with the memory.</param>
    /// <param name="participants">Resident IDs of neighbors who attended and spoke.</param>
    internal void ExchangeNews(TownEvent incident, IReadOnlyList<int> participants)
    {
        foreach (var id in participants)
        {
            var speaker = minds[id];
            foreach (var other in participants)
            {
                if (other == id) continue;
                Share(speaker, minds[other]);
                UpdateRelationship(speaker, minds[other], .06);
                speaker.Cooldowns[other] = now + 75;
            }
            var names = string.Join(", ", participants.Where(i => i != id).Select(i => residents[i].Name));
            Satisfy(speaker, new(Social: -.4, Stimulation: -.15));
            speaker.Memory.Remember(now, "social", $"Caught up with {names}.", null, incident.Id, .75);
        }
        conversationCount++;
    }
}
