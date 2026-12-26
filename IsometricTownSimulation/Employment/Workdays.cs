using IsometricTownSimulation.Activities;
using IsometricTownSimulation.Events.Scheduled;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Residents;
using IsometricTownSimulation.Venues;
using static IsometricTownSimulation.TownSimulation;

namespace IsometricTownSimulation.Employment;

/// <summary>
/// Schedules staff shifts and guides workers to their posts, including opening and closing duties.
/// </summary>
internal sealed class Workdays(TownSimulation town)
{
    /// <summary>
    /// Books rostered workers for active shifts and reconstructs their positions on startup,
    /// a clock jump, or a population increase. Emergency duties take priority.
    /// </summary>
    /// <param name="brain">Decision model containing workplace locations and existing assignments.</param>
    /// <param name="h">Current time of day in decimal town hours.</param>
    /// <param name="skipped">Whether an explicit clock change skipped normal travel.</param>
    /// <param name="firstNewResident">First newly enabled resident ID, or the population count if nobody joined.</param>
    internal void Plan(IntelligenceWorld brain, double h, bool skipped, int firstNewResident)
    {
        foreach (var shift in TownStaff.Roster.Values)
        {
            var id = shift.Id;
            if (id >= town.Population) continue;
            var n = town.Residents[id];
            var active = shift.Active(h, town.DayCycle);
            var previous = town.Schedule.Duties.GetValueOrDefault(id);
            if (previous?.Kind == "evacuation") continue;
            // Keep the same appointment through a drag within a shift. Rebuild
            // its location below without repeatedly recording an interruption.
            var kind = id == TownStaff.Carrier ? "daypost" : id == TownStaff.Publican ? VenueVisits.Club : "shopkeeper";
            var continuing = skipped && active && previous?.Kind == kind && previous.Site == shift.Site &&
                ReferenceEquals(previous.LastIntent, brain.GetCurrentIntent(id)) ? previous : null;
            if (skipped && continuing == null && previous != null && (previous.Kind != "nightpost" || active))
            {
                town.Schedule.RemoveDuty(id);
                brain.ReleaseDuty(id, previous, DecisionOutcome.Interrupted, "The clock changed during the shift.");
                if (!active && n.VisitStage == "inside" && n.Node != town.Homes.Households[id].Door) town.Homes.ResumeDayOut(brain, n);
            }
            if (!active || (continuing == null && town.Schedule.HasDuty(id)) || n.VehicleId.HasValue || n.Crossing || town.Police.IsPoliceDuty(id) ||
                town.Events.IsInspecting(id) || town.Recovery.IsRecoveryDuty(id)) continue;

            town.Homes.EndStay(brain, id);
            var shop = brain.Site(shift.Site);
            var duty = continuing ?? town.Schedule.Book(n, kind, shift.Site, new(shop.X, shop.Z), DecisionType.ScheduledObligation,
                new("Staff shift", $"The staff roster calls for work at {shop.Name}.", shift.Start, shift.End,
                    Eligibility: "Assigned employee"))!;
            if (continuing != null)
            {
                // Rewinding the mail route must restore the sorting desk.
                duty.Target = new(shop.X, shop.Z);
                duty.Yaw = duty.Progress = 0;
                duty.Arrived = -1;
                duty.Inside = false;
                duty.Pose = "";
            }
            if (id == TownStaff.Carrier) duty.Slot = -1; // Sorting precedes the first address.
            if (shift.Site == VenueVisits.Club) duty.Visit = new(town.VenueVisits.Places[0], 0);

            // Only explicit timeline edits and a new population skip travel.
            // Ordinary mornings always leave through the assigned front door.
            if (!skipped && id < firstNewResident && town.Elapsed > FixedStep) continue;
            if (!shift.Active(h, false))
            {
                town.Homes.ArriveDuringClockJump(n, town.Homes.Households[id].Door);
                continue;
            }
            if (id == TownStaff.Carrier && h > 10)
            {
                town.Scheduled.Mail.SetRouteAt(duty, h);
                town.Schedule.SkipWalkTo(duty);
                continue;
            }
            town.Homes.ArriveDuringClockJump(n, town.WalkDetours.NearestWalkNode(duty.Target));
            n.AtWorkstation = true;
            duty.Arrived = town.Elapsed;
            if (duty.Visit is { } visit)
            {
                visit.Leg = visit.Route.Length;
                n.Position = visit.Route[^1];
                n.Yaw = visit.Station.Yaw;
            }
        }
    }

    /// <summary>
    /// Guides a worker to the door and through setup, service, or the mail route as the shift progresses.
    /// </summary>
    /// <param name="d">Shift appointment whose arrival time, indoor status, and pose are updated.</param>
    /// <param name="n">Employee assigned to the shift.</param>
    /// <param name="h">Current time of day in decimal town hours.</param>
    /// <returns>True while the work assignment should remain active.</returns>
    internal bool DirectWorkday(Appointment d, Resident n, double h)
    {
        var shift = TownStaff.Roster[n.Id];
        if (!shift.Active(h, town.DayCycle)) return false;
        if (n.Id == TownStaff.Carrier && h >= 10) return town.Scheduled.Mail.DeliverMail(d, n, h);

        var shop = town.Brain.Site(d.Site);
        var atDoor = town.Walks[n.Node].Position == d.Target && !n.Crossing &&
            (n.VisitStage is "entering" or "inside" || n.VisitStage == "" && n.Position.Distance(d.Target) < .3);
        d.Inside = atDoor && h >= shift.Start;
        d.Pose = "";
        string story;
        if (d.Inside)
        {
            if (d.Arrived < 0 && n.VisitStage == "inside") d.Arrived = town.Elapsed;
            (d.Pose, story) = d.Site switch
            {
                "post" => ("sorting", "Sorting the morning letters into delivery order."),
                "market" when h < shop.Opens => ("stocking", "Setting out fresh produce before opening."),
                "hardware" when h < shop.Opens => ("arranging", "Unpacking supplies and straightening the display."),
                "diner" when h < shop.Opens => ("breakfast", "Preparing breakfast for the first diners."),
                _ => ("worker", $"Serving customers at {shop.Name}.")
            };
        }
        else if (atDoor)
        {
            var door = town.Walks[n.Node];
            d.Yaw = Math.Atan2(-door.Outward.X, -door.Outward.Z);
            story = ShopHours.OwnerAtDoor(d, h, shift.Start, shop.Name);
        }
        else story = $"Heading to {shop.Name} for work.";
        return town.Schedule.DirectToMark(d, n, town.Scheduled.Deliveries.ReceivingSupplies(n.Id) ?? story, atDoor);
    }
}
