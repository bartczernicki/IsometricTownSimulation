using Americana.Simulation.Intelligence;

namespace Americana.Simulation;

public sealed partial class TownSimulation
{
    private static readonly string[] Instruments = ["trumpet", "drum", "clarinet", "trombone"];
    internal const double MaxConcertPace = 4;
    // Reserve a trip back home before the lunch crowd disperses. At the
    // initial held 3:30 PM start the musicians can already set out on foot.
    private double BandCall => dayCycle ? 10 : 15.5;

    // Measure the actual walk, including the crossing and the last steps
    // from the path. Leave extra time to exit the house and yield to cars.
    private double BandDeparture(Neighbor n, Point mark)
    {
        var route = FindPath(walks, homes[n.Id].Door, NearestWalkNode(mark));
        var distance = walks[route[^1]].Position.Distance(mark);
        for (var i = 1; i < route.Length; i++)
            distance += walks[route[i]].Position.Distance(walks[route[i - 1]].Position);
        return 16 - (distance / n.BriskPace + 28) * TownHoursPerSecond;
    }

    private void PlanBand(IntelligenceWorld brain, double h, bool wet, bool skipped)
    {
        if (wet || h < BandCall || h >= 17 || performances.GetValueOrDefault("concert")?.Resolved == true) return;
        for (var slot = 0; slot < Instruments.Length; slot++)
        {
            if (duties.Values.Any(d => d.Kind == "band" && d.Slot == slot)) continue;
            // Keep the same four local musicians from home to performance.
            var musician = neighbors.Take(population)
                .Where(n => homes[n.Id].Building < 3 && n.Role == "walker" && brain.Residents[n.Id].Appearance!.Category != "child"
                    && !duties.ContainsKey(n.Id) && !diners.ContainsKey(n.Id) && !n.Crossing && !n.VehicleId.HasValue
                    && n.VisitStage is "" or "inside" && brain.CanAttend(n.Id, scheduled: true))
                .MinBy(n => walks[homes[n.Id].Door].Position.Distance(Bandstand));
            if (musician == null) break;
            var door = homes[musician.Id].Door;
            var mark = Bandstand + new Point((slot - 1.5) * .97, slot is 1 or 2 ? -.42 : .35);
            var member = Book(musician, "band", "gazebo", walks[door].Position, (slot - 1.5) * .19, slot)!;
            musician.ConcertPace = 0;
            member.LeaveHome = BandDeparture(musician, mark) - slot * 1.5 * TownHoursPerSecond;
            member.Meeting = mark;
            // Reconstruct a missed departure on a moving clock. At a held
            // 4 PM we can watch each person walk all the way from home.
            if (skipped || elapsed <= FixedStep)
            {
                if (dayCycle && h >= member.LeaveHome)
                {
                    member.Target = mark;
                    member.Meeting = null;
                    SkipWalkTo(member);
                }
                else ArriveDuringClockJump(musician, door);
            }
        }
    }

    private bool DirectMusician(Appointment d, Neighbor n, double h, bool wet)
    {
        if (wet || h < BandCall || h >= 17) return false;
        d.Pose = "";
        d.Progress = 0;
        if (d.Meeting is { } mark)
        {
            var home = homes[n.Id].Door;
            var inside = n.Node == home && n.VisitStage == "inside";
            if (!inside || h < d.LeaveHome)
            {
                var at = n.Node == home && n.Position.Distance(d.Target) < .32 && !n.Crossing;
                d.Inside = inside || at || n.Node == home && n.VisitStage == "entering";
                return DirectToMark(d, n, inside ? "Getting ready for the concert at home." :
                    "Heading home to pick up an instrument.", at, intelligence!.Residents[n.Id].HomePlaceId);
            }
            d.Target = mark;
            d.Meeting = null;
            d.Inside = false;
        }
        var ready = AtMark(d);
        // The player can start the clock while the quartet is still walking
        // from home at 3:30. Allow a brisk dash to make up lost time without
        // skipping the trip or bypassing the crossing controller.
        if (dayCycle && !ready && h is >= 15.5 and < 16)
        {
            var remaining = (16 - h) / TownHoursPerSecond;
            var distance = Math.Abs(n.Position.X - d.Target.X) + Math.Abs(n.Position.Z - d.Target.Z);
            n.ConcertPace = Math.Min(MaxConcertPace, distance / Math.Max(.5, remaining - 4));
        }
        if (ready && h >= 16)
        {
            if (d.Arrived < 0) d.Arrived = elapsed;
            d.Pose = Instruments[d.Slot];
            d.Progress = elapsed % 4 / 4;
        }
        return DirectToMark(d, n, !ready ? "Walking to the Saturday Bandstand." :
            h < 16 ? "Waiting for the four o’clock concert." : "Playing in the Maplewood Municipal Band.", ready);
    }
}
