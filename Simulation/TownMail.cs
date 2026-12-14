using Americana.Simulation.Intelligence;

namespace Americana.Simulation;

public sealed partial class TownSimulation
{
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
            var gap = n.Position.Distance(MailStand);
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
