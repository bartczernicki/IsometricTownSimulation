namespace IsometricTownSimulation.Intelligence;

public sealed partial class IntelligenceWorld
{
    // A physical host owns invitations and announces only groups that meet.
    // A standalone mind simulation has no walker controller.
    internal Action<string, double, double, bool>? InviteGathering { get; set; }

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

    // Called once after each participant has had time to speak. One group
    // conversation can create several relationships but only one memory each.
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
