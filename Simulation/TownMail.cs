using Americana.Simulation.Intelligence;

namespace Americana.Simulation;

public sealed partial class TownSimulation
{
    // Follow the east avenue from Wilson's to Elm Court, then cross once
    // and walk back down Maple Court. The first three are existing mailboxes.
    private static readonly (int House, double Hour)[] MailRoute =
        [(2, 10), (0, 10.5), (1, 11), (6, 11.75), (4, 12.25), (8, 12.85),
         (7, 14.15), (3, 14.75), (5, 15.5)];

    private void SetMailTarget(Appointment duty)
    {
        var house = MailRoute[duty.Slot].House;
        if (house < 3)
        {
            duty.Target = walks[mailboxNodes[house]].Position;
            duty.Yaw = Math.PI;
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

    private bool DeliverMail(Appointment d, Neighbor n, double h)
    {
        if (d.Slot == MailRoute.Length)
            return DirectToMark(d, n, "Checking the last address on the route.", true);
        if (d.Slot < 0)
        {
            d.Slot = 0;
            SetMailTarget(d);
        }
        var (house, earliest) = MailRoute[d.Slot];
        var at = AtMark(d);
        if (!at || dayCycle && h < earliest)
        {
            d.Arrived = -1;
            d.Progress = 0;
            d.Pose = "";
            return DirectToMark(d, n, at ? "Sorting letters for the next address." : "Walking the neighborhood mail route.", at, $"home-{house}");
        }
        if (d.Arrived < 0) d.Arrived = elapsed;
        d.Pose = "delivering";
        d.Progress = Math.Clamp((elapsed - d.Arrived) / 5, 0, 1);
        var address = $"home-{house}";
        if (d.Progress == 1)
        {
            intelligence!.RecallSaturday(n.Id, $"Delivered mail to {intelligence.Site(address).Name}.",
                new NeedDelta(WorkObligation: -.1));
            d.Pose = "";
            if (++d.Slot < MailRoute.Length) SetMailTarget(d);
            return DirectToMark(d, n, "Checking the next letter.", d.Slot == MailRoute.Length);
        }
        return DirectToMark(d, n, "Delivering a letter", true, address);
    }

    private static readonly Point MailStand = new(-33.1, -47.86);
    private int nightClerk = -1;
    private bool MailHours => ClockHour >= 22 || ClockHour < 6;

    private void PlanMailShift(IntelligenceWorld brain, bool skipped)
    {
        if (!MailHours && !(dayCycle && ClockHour is >= 20 and < 22)) return;
        // Population changes are planned before the old appointments are removed.
        if (duties.GetValueOrDefault(nightClerk) is { Kind: "nightpost" } current && StillExpected(current))
        {
            if (skipped && MailHours && !AtMark(current)) SkipWalkTo(current);
            return;
        }
        Neighbor? best = null;
        var distance = double.MaxValue;
        for (var id = 0; id < population; id++)
        {
            var n = neighbors[id];
            if (n.Role != "postal" || brain.Residents[id].Appearance!.Category == "child" ||
                n.VehicleId.HasValue || n.Crossing || duties.ContainsKey(id) || diners.ContainsKey(id) ||
                inspections.ContainsKey(id) || n.VisitStage is "entering" or "exiting" or "retreating" ||
                homes[id].Phase == HomePhase.Away && !brain.CanGoHome(id, false)) continue;
            // Alice can still cover the platform if she is the only postal worker.
            var gap = n.Position.Distance(MailStand) + (id == TownStaff.Carrier ? 500 : 0);
            if (gap >= distance) continue;
            distance = gap;
            best = n;
        }
        if (best == null) return;
        nightClerk = best.Id;
        EndStay(brain, nightClerk);
        var shift = Book(best, "nightpost", "platform", MailStand)!;
        if (MailHours && (skipped || paused)) SkipWalkTo(shift);
    }

    private string MailStory(Appointment d, bool at)
    {
        if (!at) return "Walking to the station for the overnight mail shift.";
        if (MailHours && TrainSchedule.Sample(elapsed).State == TrainSchedule.Phase.AtPlatform)
        {
            d.Pose = "nightmail";
            d.Progress = TrainSchedule.StopProgress(elapsed);
            return "Sorting the mail from Chicago into canvas sacks.";
        }
        d.Arrived = -1;
        d.Pose = "mailwatch";
        d.Progress = elapsed % 12 / 12;
        return "Checking the time under the station canopy.";
    }

    private string EventTitle(TownEvent e) => e.Kind == "breakdown" && e.TargetId is int id && repairs.TryGetValue(id, out var job)
        ? RepairTitle(job) : e.Kind != "train" ? e.Title :
        MailHours ? "The night mail from Chicago" : "The Chicago train brings mail and returning families";
}
