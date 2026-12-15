using Americana.Simulation.Intelligence;

namespace Americana.Simulation;

// Fixed members of the existing roster. Store hours govern visitors, while
// these private shifts also cover opening the shop and closing the bar.
internal static class TownStaff
{
    public const int Carrier = 11, Publican = 16, Hardware = 19, Diner = 23, Market = 38;
    internal sealed record Shift(int Id, string Site, double Start, double End, double Leave)
    {
        public bool Active(double hour, bool includeCommute) => Start > End
            ? hour >= (includeCommute ? Leave : Start) || hour < End
            : hour >= (includeCommute ? Leave : Start) && hour < End;
    }

    internal static readonly Dictionary<int, Shift> Roster = new()
    {
        [Carrier] = new(Carrier, "post", 9, 16, 8.25),
        [Market] = new(Market, "market", 5, 16, 4.25),
        [Hardware] = new(Hardware, "hardware", 6, 16, 4.75),
        [Diner] = new(Diner, "diner", 5, 16, 4.25),
        [Publican] = new(Publican, "tavern", 16, 3.5, 15)
    };

    internal static bool HasOwner(string site, int population) =>
        Roster.Values.Any(shift => shift.Id < population && shift.Site == site && shift.Id != Carrier);
}

public sealed partial class TownSimulation
{
    private void PlanWorkdays(IntelligenceWorld brain, double h, bool skipped, int firstNewResident)
    {
        foreach (var shift in TownStaff.Roster.Values)
        {
            var id = shift.Id;
            if (id >= population) continue;
            var n = neighbors[id];
            var active = shift.Active(h, dayCycle);
            var previous = duties.GetValueOrDefault(id);
            if (previous?.Kind == "evacuation") continue;
            if (skipped && previous != null && (previous.Kind != "nightpost" || active))
            {
                duties.Remove(id);
                brain.ReleaseDuty(id);
                if (!active && n.VisitStage == "inside" && n.Node != homes[id].Door) ResumeDayOut(brain, n);
            }
            if (!active || duties.ContainsKey(id) || n.VehicleId.HasValue || n.Crossing || IsPoliceDuty(id) ||
                inspections.ContainsKey(id) || IsRecoveryDuty(id)) continue;

            EndStay(brain, id);
            var shop = brain.Site(shift.Site);
            var kind = id == TownStaff.Carrier ? "daypost" : id == TownStaff.Publican ? Club : "shopkeeper";
            var duty = Book(n, kind, shift.Site, new(shop.X, shop.Z))!;
            if (id == TownStaff.Carrier) duty.Slot = -1; // Sorting precedes the first address.
            if (shift.Site == Club) duty.Visit = new(venues[0], 0);

            // Only explicit timeline edits and a new population skip travel.
            // Ordinary mornings always leave through the assigned front door.
            if (!skipped && id < firstNewResident && elapsed > FixedStep) continue;
            if (!shift.Active(h, false))
            {
                ArriveDuringClockJump(n, homes[id].Door);
                continue;
            }
            if (id == TownStaff.Carrier && h > 10)
            {
                duty.Slot = Array.FindLastIndex(MailRoute, stop => h >= stop.Hour);
                SetMailTarget(duty);
                SkipWalkTo(duty);
                continue;
            }
            ArriveDuringClockJump(n, NearestWalkNode(duty.Target));
            n.AtWorkstation = true;
            duty.Arrived = elapsed;
            if (duty.Visit is { } visit)
            {
                visit.Leg = visit.Route.Length;
                n.Position = visit.Route[^1];
                n.Yaw = visit.Station.Yaw;
            }
        }
    }

    private bool DirectWorkday(Appointment d, Neighbor n, double h)
    {
        var shift = TownStaff.Roster[n.Id];
        if (!shift.Active(h, dayCycle)) return false;
        if (n.Id == TownStaff.Carrier && h >= 10) return DeliverMail(d, n, h);

        var shop = intelligence!.Site(d.Site);
        var atDoor = walks[n.Node].Position == d.Target && !n.Crossing &&
            (n.VisitStage is "entering" or "inside" || n.VisitStage == "" && n.Position.Distance(d.Target) < .3);
        d.Inside = atDoor && h >= shift.Start;
        d.Pose = "";
        string story;
        if (d.Inside)
        {
            if (d.Arrived < 0 && n.VisitStage == "inside") d.Arrived = elapsed;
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
            var door = walks[n.Node];
            d.Yaw = Math.Atan2(-door.Outward.X, -door.Outward.Z);
            story = $"Waiting to start the shift at {shop.Name}.";
            if (d.Kind == "shopkeeper" && h >= shift.Start - 6 * TownHoursPerSecond)
            {
                d.Pose = "opening";
                d.Progress = Math.Clamp(1 - (shift.Start - h) / (6 * TownHoursPerSecond), 0, 1);
                story = $"Unlocking {shop.Name} to get ready for the day.";
            }
        }
        else story = $"Heading to {shop.Name} for work.";
        return DirectToMark(d, n, ReceivingSupplies(n.Id) ?? story, atDoor);
    }
}
