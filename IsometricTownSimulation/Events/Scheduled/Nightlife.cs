using IsometricTownSimulation.Activities;
using IsometricTownSimulation.Employment;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Layouts;
using IsometricTownSimulation.Venues;

namespace IsometricTownSimulation.Events.Scheduled;

/// <summary>
/// Fills Ott’s Bar in stages from supper through the late piano set.
/// Coordinates the bartender, drink orders and turnover of seats while
/// patrons listen to music, dance or stay for the final round.
/// </summary>
internal sealed class Nightlife(TownSimulation town)
{
    internal const string Site = "tavern";
    private readonly Dictionary<int, double> lastNightOut = [];
    private const double ServiceDuration = 1.5, DrinkDuration = 6;
    private static readonly string[] DrinkStories =
        ["Sipping a first glass at the counter.", "Taking a second round slowly.", "Finishing a third glass at Ott’s Bar."];
    private static readonly string[] WaitingStories =
        ["Waiting for the bartender.", "One glass down. Waiting for a refill.", "Two glasses down. One last round."];
    private int servingGuest = -1;
    private double pourStarted = -1;

    internal static Venue CreateVenue() => new(Site, TownLayout.Club, 17, LastCall.CloseHour, Attendance);

    private static int Attendance(double hour, bool dayCycle) => hour switch
    {
        >= 17 and < 19 => 4,
        >= 19 and < 20 => 6,
        >= 20 and < 21 => 8,
        >= 21 or < LastCall.CloseHour => 12,
        _ => 0
    };

    internal int ServingGuest => servingGuest;
    internal double PourProgress => pourStarted < 0 ? 0 : Math.Clamp((town.Elapsed - pourStarted) / ServiceDuration, 0, 1);
    internal double DrinkProgress(Visit v) => v.ServedAt < 0 ? 0 : Math.Clamp((town.Elapsed - v.ServedAt) / DrinkDuration, 0, 1);

    internal void Reset()
    {
        lastNightOut.Clear();
        ResetCounter();
    }

    internal void ResetCounter()
    {
        servingGuest = -1;
        pourStarted = -1;
    }

    internal bool RecentlyVisited(int id) => town.Elapsed - lastNightOut.GetValueOrDefault(id, -1000) < 80;
    internal void RecordDeparture(int id) => lastNightOut[id] = town.Elapsed;

    internal void RestoreBartender(int firstNewResident)
    {
        // A small population may have borrowed a bartender. Hand the single
        // counter station back to the owner when the population is restored.
        if (firstNewResident > TownStaff.Publican || town.Population <= TownStaff.Publican ||
            town.Schedule.Duties.Values.FirstOrDefault(d => d.Site == Site && d.Slot == 0 && d.Actor != TownStaff.Publican) is not { } relief)
            return;
        town.Schedule.RemoveDuty(relief.Actor);
        town.Brain.ReleaseDuty(relief.Actor, relief, DecisionOutcome.Interrupted,
            "The regular bartender returned to the counter.");
        var n = town.Resident(relief.Actor);
        if (n.VisitStage == "inside" && n.Node == town.VenueVisits.Tavern.Door) town.Homes.ResumeDayOut(town.Brain, n);
        ResetCounter();
    }

    // A round starts only when both people are physically at the counter.
    // Elapsed simulation time advances the handoff and the guest's own sips.
    // A clock edit can fill the stools but cannot credit unobserved drinks.
    internal void ServeCounter(double hour)
    {
        if (!town.VenueVisits.Tavern.IsOpen(hour)) { ResetCounter(); return; }
        Appointment? bartender = null, next = null;
        foreach (var d in town.Schedule.Duties.Values)
        {
            if (d.Site != Site || d.Actor >= town.Population || d.Slot >= town.VenueVisits.Tavern.StaffAndGuests(hour) ||
                d.Arrived < 0 || d.Visit is not { Leaving: false } visit || town.Resident(d.Actor).VisitStage != "inside" ||
                !town.Brain.Assigned(d.Actor)) continue;
            if (visit.Station.Task == "bartender") { bartender = d; continue; }
            if (visit.Drinks >= 3 ||
                town.Brain.Residents[d.Actor].Appearance!.Category == "child") continue;
            // Diners and dancers share the last rounds at their tables.
            // Their sips take the same simulation time as a counter drink.
            if (visit.Station.Task != "toast")
            {
                if (!LastCall.FinalSet(hour, town.DayCycle) || visit.Station.Task is not ("supper" or "swingdance")) continue;
                if (visit.ServedAt < 0 && town.Elapsed >= visit.FinishedAt + 4 + d.Slot % 3 &&
                    town.Schedule.Duties.Values.Any(b => b.Pose == "bartender" && b.Arrived >= 0))
                    visit.ServedAt = town.Elapsed;
                if (visit.ServedAt < 0) continue;
            }
            if (visit.ServedAt >= 0)
            {
                if (town.Elapsed - visit.ServedAt < DrinkDuration) continue;
                visit.ServedAt = -1;
                visit.FinishedAt = town.Elapsed;
                visit.Drinks++;
                if (visit.Drinks == 3)
                    town.Brain.RecallSaturday(d.Actor, "Finished three rounds at Ott’s Bar and decided to walk home.",
                        new NeedDelta(Comfort: .12));
                continue;
            }
            if (visit.FinishedAt >= 0 && town.Elapsed - visit.FinishedAt < 2) continue;
            if (d.Actor == servingGuest || next?.Actor != servingGuest &&
                (next == null || visit.Drinks < next.Visit!.Drinks ||
                 visit.Drinks == next.Visit.Drinks && d.Slot < next.Slot))
                next = d;
        }
        var guest = bartender == null ? -1 : next?.Actor ?? -1;
        if (guest != servingGuest) { servingGuest = guest; pourStarted = -1; }
        if (servingGuest < 0 || Math.Abs(town.Resident(bartender!.Actor).Position.X - town.Resident(guest).Position.X) > .01) return;
        if (pourStarted < 0) pourStarted = town.Elapsed;
        if (town.Elapsed - pourStarted < ServiceDuration) return;
        next!.Visit!.ServedAt = town.Elapsed;
        ResetCounter();
    }

    // A held clock still lets customers finish and turn over their seats.
    internal bool FinishedVisit(Visit visit, int slot, int id, double age, bool finalSet) =>
        !finalSet && (visit.Station.Task == "supper" && age >= 92 + slot * 8 + id % 37 ||
                      visit.Drinks == 3 && town.Elapsed - visit.FinishedAt >= 3 + id % 4);

    internal string Story(Appointment duty, Visit visit, bool finalSet)
    {
        if (duty.Pose == "toast")
            return visit.Drinks == 3 && finalSet ? "Listening to the last songs before closing." :
                visit.Drinks == 3 ? "Feeling unsteady after three drinks. Time to walk home." :
                visit.ServedAt >= 0 ? DrinkStories[visit.Drinks] : WaitingStories[visit.Drinks];
        if (duty.Pose == "bartender" && servingGuest >= 0)
            return pourStarted < 0 ? "Moving along the bar to the next stool." : "Sliding a fresh glass across the counter.";
        if (visit.Leaving) return "Leaving Ott’s Bar.";
        return duty.Pose switch
        {
            "piano" => "Playing a boogie-woogie number at Ott’s Bar.",
            "bartender" => "Polishing the glasses and tending bar.",
            "barsetup" => "Polishing glassware and setting up Ott’s Bar.",
            "barclean" => "Wiping down the counter and closing up Ott’s Bar.",
            "tabletoast" or "dancetoast" => "Sharing a last round at Ott’s Bar.",
            "supper" => "Sharing a late supper at Ott’s Bar.",
            "swingdance" => "Swing dancing to the piano.",
            _ => "Heading to Ott’s Bar."
        };
    }
}
