using IsometricTownSimulation.Activities;
using IsometricTownSimulation.Employment;
using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Layouts;
using IsometricTownSimulation.Residents;

namespace IsometricTownSimulation.Events.Scheduled;

/// <summary>
/// Directs the daytime carrier along nine residential stops and assigns
/// a clerk to the overnight station shift. The clerk sorts mail while the
/// Chicago train is at the platform.
/// </summary>
internal sealed class Mail(TownSimulation town)
{
    // Follow the east avenue from Wilson's to Elm Court, then cross once
    // and walk back down Maple Court. The first three are existing mailboxes.
    private static readonly (int House, double Hour)[] MailRoute =
        [(2, 10), (0, 10.5), (1, 11), (6, 11.75), (4, 12.25), (8, 12.85),
         (7, 14.15), (3, 14.75), (5, 15.5)];

    /// <summary>
    /// Resumes the daytime mail route at the latest stop due after a clock jump.
    /// </summary>
    /// <param name="duty">The carrier's appointment to redirect to the selected address.</param>
    /// <param name="h">The town time in fractional hours, at or after the first stop at 10 AM.</param>
    internal void SetRouteAt(Appointment duty, double h)
    {
        duty.Slot = Array.FindLastIndex(MailRoute, stop => h >= stop.Hour);
        SetMailTarget(duty);
    }

    /// <summary>
    /// Positions the carrier's target beside the current mailbox or apartment mail bank
    /// and clears the previous stop's arrival and delivery progress.
    /// </summary>
    /// <param name="duty">The carrier's appointment with its slot set to a valid route index.</param>
    private void SetMailTarget(Appointment duty)
    {
        var house = MailRoute[duty.Slot].House;
        if (house < 3)
        {
            duty.Target = town.Mailbox(house);
            duty.Yaw = town.MailboxYaw(house);
        }
        else
        {
            var bank = TownLayout.CourtMail[house - 3];
            duty.Target = new(bank.X + .61 * bank.Facing, bank.Z);
            duty.Yaw = -bank.Facing * Math.PI / 2;
        }
        duty.Inside = false;
        duty.Progress = 0;
        duty.Pose = "";
        duty.Arrived = -1;
    }

    /// <summary>
    /// Guides the carrier to each address, waits for the scheduled delivery time on a running clock
    /// and records completed deliveries before selecting the next stop.
    /// </summary>
    /// <param name="d">The mail assignment tracking the stop index and handoff progress.</param>
    /// <param name="n">The carrier whose delivery is recorded.</param>
    /// <param name="h">The current town time in fractional hours on the 24-hour clock.</param>
    /// <returns><see langword="true"/> to keep the carrier on duty, including after the last stop until the shift ends.</returns>
    internal bool DeliverMail(Appointment d, Resident n, double h)
    {
        if (d.Slot == MailRoute.Length)
            return town.Schedule.DirectToMark(d, n, "Checking the last address on the route.", true);
        if (d.Slot < 0)
        {
            d.Slot = 0;
            SetMailTarget(d);
        }
        var (house, earliest) = MailRoute[d.Slot];
        var at = town.Schedule.AtMark(d);
        if (!at || town.DayCycle && h < earliest)
        {
            d.Arrived = -1;
            d.Progress = 0;
            d.Pose = "";
            return town.Schedule.DirectToMark(d, n, at ? "Sorting letters for the next address." : "Walking the neighborhood mail route.", at, $"home-{house}");
        }
        if (d.Arrived < 0) d.Arrived = town.Elapsed;
        d.Pose = "delivering";
        d.Progress = Math.Clamp((town.Elapsed - d.Arrived) / 5, 0, 1);
        var address = $"home-{house}";
        if (d.Progress == 1)
        {
            town.Brain.RecallSaturday(n.Id, $"Delivered mail to {town.Brain.Site(address).Name}.",
                new NeedDelta(WorkObligation: -.1));
            d.Pose = "";
            if (++d.Slot < MailRoute.Length) SetMailTarget(d);
            return town.Schedule.DirectToMark(d, n, "Checking the next letter.", d.Slot == MailRoute.Length);
        }
        return town.Schedule.DirectToMark(d, n, "Delivering a letter", true, address);
    }

    private static readonly Point MailStand = new(-33.1, -47.86);
    private int nightClerk = -1;
    internal int NightClerk => nightClerk;
    internal void Reset() => nightClerk = -1;
    internal bool MailHours => town.ClockHour >= 22 || town.ClockHour < 6;

    /// <summary>
    /// Retains an existing night clerk or books an available postal worker for the platform,
    /// preferring to leave the daytime carrier free.
    /// </summary>
    /// <param name="brain">The controller used to check availability and end the selected clerk's stay at home.</param>
    /// <param name="skipped">Whether a clock jump may have skipped part of the journey.</param>
    internal void Plan(IntelligenceWorld brain, bool skipped)
    {
        if (!MailHours && !(town.DayCycle && town.ClockHour is >= 20 and < 22)) return;
        // Population changes are planned before the old appointments are removed.
        if (town.Schedule.Duties.GetValueOrDefault(nightClerk) is { Kind: "nightpost" } current && town.Schedule.StillExpected(current))
        {
            if (skipped && MailHours && !town.Schedule.AtMark(current)) town.Schedule.SkipWalkTo(current);
            return;
        }
        Resident? best = null;
        var distance = double.MaxValue;
        for (var id = 0; id < town.Population; id++)
        {
            var n = town.Resident(id);
            if (n.Role != "postal" || brain.Residents[id].Appearance!.Category == "child" ||
                n.VehicleId.HasValue || n.Crossing || town.Schedule.HasDuty(id) || town.Scheduled.IsDining(id) ||
                town.Events.IsInspecting(id) || n.VisitStage is "entering" or "exiting" or "retreating" ||
                town.Homes.IsAway(id) && !brain.CanGoHome(id, false)) continue;
            // Alice can still cover the platform if she is the only postal worker.
            var gap = n.Position.Distance(MailStand) + (id == TownStaff.Carrier ? 500 : 0);
            if (gap >= distance) continue;
            distance = gap;
            best = n;
        }
        if (best == null) return;
        nightClerk = best.Id;
        town.Homes.EndStay(brain, nightClerk);
        var shift = town.Schedule.Book(best, "nightpost", "platform", MailStand, DecisionType.ScheduledObligation,
            new("Night mail", "Sort incoming mail at the railway station.", 22, 6, Eligibility: "Available postal worker"))!;
        if (MailHours && (skipped || town.Paused)) town.Schedule.SkipWalkTo(shift);
    }

    /// <summary>
    /// Guides the night clerk to the platform and synchronizes sorting with the train's stop.
    /// </summary>
    /// <param name="d">The platform assignment and current sorting pose.</param>
    /// <param name="n">The postal worker on the overnight shift.</param>
    /// <param name="h">The current town time in fractional hours on the 24-hour clock.</param>
    /// <param name="at">Whether the resident has reached the current target.</param>
    /// <returns><see langword="true"/> while the approach or night shift is active.</returns>
    internal bool DirectNight(Appointment d, Resident n, double h, bool at)
    {
        if (!MailHours && !(town.DayCycle && h >= 20)) return false;
        return town.Schedule.DirectToMark(d, n, MailStory(d, at), at);
    }

    /// <summary>
    /// Sets the waiting or sorting pose when the clerk reaches the platform,
    /// matching the sorting animation to the train's stop.
    /// </summary>
    /// <param name="d">The overnight appointment whose pose and timing may change.</param>
    /// <param name="at">Whether the clerk is at the mail stand.</param>
    /// <returns>The current travel, waiting or sorting description.</returns>
    private string MailStory(Appointment d, bool at)
    {
        if (!at) return "Walking to the station for the overnight mail shift.";
        if (MailHours && Train.AtPlatform(town.Elapsed))
        {
            d.Pose = "nightmail";
            d.Progress = Train.StopProgress(town.Elapsed);
            return "Sorting the mail from Chicago into canvas sacks.";
        }
        d.Arrived = -1;
        d.Pose = "mailwatch";
        d.Progress = town.Elapsed % 12 / 12;
        return "Checking the time under the station canopy.";
    }
}
