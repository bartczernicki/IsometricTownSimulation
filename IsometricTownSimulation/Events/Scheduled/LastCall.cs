using IsometricTownSimulation.Activities;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Venues;
using static IsometricTownSimulation.TownSimulation;

namespace IsometricTownSimulation.Events.Scheduled;

/// <summary>
/// Holds patrons through the final set at Ott’s Bar and staggers departures
/// at 2 AM. Selects which guests walk home unsteadily and which need a rest.
/// The schedule shortcut stages the same crowd without inventing drinks.
/// </summary>
internal sealed class LastCall(TownSimulation town, int seed)
{
    internal const int CloseHour = 2;
    private readonly SeededRandom random = new(SeededRandom.Derive(seed, 600_000));
    private readonly HashSet<int> guests = [];

    internal bool Planned { get; private set; }
    internal IReadOnlySet<int> Guests => guests;
    internal bool CrowdAtDoor => guests.Any(id => id < town.Population &&
        town.Resident(id) is { VisitStage: "inside" or "exiting" or "retreating" } n && n.Node == town.VenueVisits.Tavern.Door);

    internal static bool InWindow(double hour) => hour is >= CloseHour and < 2.5;
    internal static bool FinalSet(double hour, bool dayCycle) => dayCycle && hour is >= 1 and < CloseHour;

    internal void Reset()
    {
        Planned = false;
        guests.Clear();
    }

    internal void Plan(double hour, bool skipped, bool staged)
    {
        var atClosing = InWindow(hour);
        var started = town.Program.Enter(BarClosing, atClosing);
        if (!atClosing && !CrowdAtDoor) Reset();
        if (Planned || !(staged || started && !skipped && town.DayCycle)) return;
        if (staged) StageCrowd();
        PlanDepartures(staged);
    }

    internal bool IsGuest(Appointment d) => d.Actor < town.Population && d.Site == town.VenueVisits.Tavern.Id && d.Slot >= 2 &&
        d.Visit is { Leaving: false } && town.Resident(d.Actor) is { VisitStage: "inside" } n && n.Node == town.VenueVisits.Tavern.Door &&
        town.Brain.Residents[d.Actor].Appearance!.Category != "child" && town.Schedule.StillExpected(d);

    private void StageCrowd()
    {
        var club = town.VenueVisits.Tavern;
        var occupied = town.Schedule.Duties.Values.Where(d => d.Visit?.Building == club).Select(d => d.Slot).ToHashSet();
        for (var slot = 2; slot < club.Stations.Length; slot++)
        {
            if (occupied.Contains(slot)) continue;
            if (!town.VenueVisits.TryBookVisitor(club, slot, staging: true)) break;
        }
    }

    private void PlanDepartures(bool staged)
    {
        Planned = true;
        var patrons = town.Schedule.Duties.Values.Where(IsGuest).OrderBy(d => random.Next()).ToArray();
        guests.UnionWith(patrons.Select(d => d.Actor));
        if (patrons.Length == 0) return;
        int RoundShare(double share) => (int)(share + random.Next());
        var count = RoundShare(patrons.Length * random.Between(.5, .9));
        var min = (patrons.Length + 1) / 2;
        var max = patrons.Length * 9 / 10;
        if (min <= max) count = Math.Clamp(count, min, max);
        var severe = RoundShare(count / 2.0);
        for (var i = 0; i < patrons.Length; i++)
        {
            var visit = patrons[i].Visit!;
            visit.ClosingUnsteady = i < count;
            visit.StagedClosing = staged;
            if (i < severe) visit.SleepDuration = random.Between(2, 5) / TownHoursPerSecond;
        }
    }

    // The two pairs of counter stools are separated by a supper table.
    // Successive pairs enter the aisle three seconds apart.
    internal void QueueDeparture(Visit visit, int slot, bool waiting)
    {
        if (!waiting) visit.LeaveAt = -1;
        else if (visit.LeaveAt < 0) visit.LeaveAt = town.Elapsed + 3 * (slot < 2 ? 5 : slot / 2 - 1);
    }

    internal int ChooseRestSlot(int slots) => (int)(random.Next() * slots);
}
