using Americana.Simulation.Intelligence;

namespace Americana.Simulation;

public sealed partial class TownSimulation
{
    public sealed record GroundMark(int Id, double X, double Z, double Opacity);
    private readonly List<(int Id, Point Spot, double Impact)> curbMarks = [];
    private const double MarkLifetime = 4 / TownHoursPerSecond, MarkFade = .5 / TownHoursPerSecond;
    private static readonly double[] CurbOffsets = [-2.8, 2.8, -4.1, 4.1];
    private int nextMark;

    private GroundMark[] GroundMarks()
    {
        if (curbMarks.Count == 0) return [];
        var marks = new GroundMark[curbMarks.Count];
        for (var i = 0; i < marks.Length; i++)
        {
            var (id, spot, impact) = curbMarks[i];
            var remaining = MarkLifetime - (elapsed - impact);
            marks[i] = new(id, spot.X, spot.Z, Math.Clamp(remaining / MarkFade, 0, 1));
        }
        return marks;
    }

    private const double ServiceDuration = 1.5, DrinkDuration = 6;
    private static readonly string[] DrinkStories =
        ["Sipping a first glass at the counter.", "Taking a second round slowly.", "Finishing a third glass at the Night Owl."];
    private static readonly string[] WaitingStories =
        ["Waiting for the bartender.", "One glass down. Waiting for a refill.", "Two glasses down. One last round."];
    private int servingGuest = -1, nightDepartures;
    private double pourStarted = -1;

    // A round starts only when both people are physically at the counter.
    // Elapsed simulation time advances the handoff and the guest's own sips.
    // A clock edit can fill the stools but cannot credit unobserved drinks.
    private void ServeCounter(double hour)
    {
        if (paused) return;
        while (curbMarks.Count > 0 && elapsed - curbMarks[0].Impact >= MarkLifetime) curbMarks.RemoveAt(0);
        if (!venues[0].IsOpen(hour)) { servingGuest = -1; pourStarted = -1; return; }
        Appointment? bartender = null, next = null;
        foreach (var d in duties.Values)
        {
            if (d.Site != Club || d.Actor >= population || d.Slot >= venues[0].StaffAndGuests(hour) ||
                d.Arrived < 0 || d.Visit is not { Leaving: false } visit || neighbors[d.Actor].VisitStage != "inside" ||
                !intelligence!.Assigned(d.Actor)) continue;
            if (visit.Station.Task == "bartender") { bartender = d; continue; }
            if (visit.Station.Task != "toast" || visit.Drinks >= 3 ||
                intelligence.Residents[d.Actor].Appearance!.Category == "child") continue;
            if (visit.ServedAt >= 0)
            {
                if (elapsed - visit.ServedAt < DrinkDuration) continue;
                visit.ServedAt = -1;
                visit.FinishedAt = elapsed;
                visit.Drinks++;
                if (visit.Drinks == 3)
                    intelligence.RecallSaturday(d.Actor, "Finished three rounds at the Night Owl and decided to walk home.",
                        new NeedDelta(Comfort: .12));
                continue;
            }
            if (visit.FinishedAt >= 0 && elapsed - visit.FinishedAt < 2) continue;
            if (d.Actor == servingGuest || next?.Actor != servingGuest &&
                (next == null || visit.Drinks < next.Visit!.Drinks ||
                 visit.Drinks == next.Visit.Drinks && d.Slot < next.Slot))
                next = d;
        }
        var guest = bartender == null ? -1 : next?.Actor ?? -1;
        if (guest != servingGuest) { servingGuest = guest; pourStarted = -1; }
        if (servingGuest < 0 || Math.Abs(neighbors[bartender!.Actor].Position.X - neighbors[guest].Position.X) > .01) return;
        if (pourStarted < 0) pourStarted = elapsed;
        if (elapsed - pourStarted < ServiceDuration) return;
        next!.Visit!.ServedAt = elapsed;
        servingGuest = -1;
        pourStarted = -1;
    }

    private sealed class NightWalk(bool unwell)
    {
        public bool Unwell = unwell, Marked;
        public double Outside = -1, Stopped = -1;
        public Point? Curb;
    }

    // The reverse aisle walk has reached the inside of the door. Give this
    // visitor a separate walking appointment before freeing the bar stool.
    // The house planner and car controller cannot claim them until they arrive.
    private bool StartWalkHome(IntelligenceWorld brain, Appointment old)
    {
        if (old.Visit is not { Drinks: 3, Leaving: true, Leg: < 0 } || old.Actor >= population ||
            !brain.Assigned(old.Actor)) return false;
        var guest = neighbors[old.Actor];
        var unwell = nightDepartures++ % 5 == 0 && !duties.Values.Any(d => d.WalkHome is { Unwell: true });
        var walk = Book(guest, "nightwalk", $"bed-{guest.Id}", walks[homes[guest.Id].Door].Position)!;
        walk.WalkHome = new(unwell);
        return DirectWalkHome(walk, guest, walk.WalkHome);
    }

    private Point? FindCurb(Neighbor guest)
    {
        var door = venues[0].Doorstep;
        for (var i = 0; i < CurbOffsets.Length; i++)
        {
            var dx = CurbOffsets[(nextMark + i) % CurbOffsets.Length];
            var curb = door + new Point(dx, .44);
            if (!WalkingBodyClear(door, curb, NearbyCars(door, 10), .5) ||
                NearbyResidents(curb, 2).Any(n => n != guest && n.Position.Distance(curb) < 1.15)) continue;
            return curb;
        }
        return null;
    }

    private bool DirectWalkHome(Appointment d, Neighbor n, NightWalk walk)
    {
        var door = homes[n.Id].Door;
        if (n.Node == door && n.VisitStage == "inside") return false;
        if (n.VisitStage == "" && walk.Outside < 0)
        {
            walk.Outside = elapsed;
            if (walk.Unwell && (walk.Curb = FindCurb(n)) == null) walk.Unwell = false;
        }
        var age = walk.Outside < 0 ? 0 : elapsed - walk.Outside;
        d.Progress = 0;
        d.Pose = walk.Outside < 0 || age >= 24 ? "" : "stagger";
        if (walk.Curb is { } curb)
        {
            if (walk.Stopped < 0 && n.Position.Distance(curb) < .03) walk.Stopped = elapsed;
            if (walk.Stopped >= 0)
            {
                var t = elapsed - walk.Stopped;
                d.Pose = t < 4 ? "sick" : "recover";
                d.Progress = t < 4 ? t / 4 : Math.Min(1, (t - 4) / 3);
                // The first droplet in night-walk.js falls from 26% to 39%
                // of the four-second bend. Its mark outlives both heaves.
                const double firstImpact = .39 * 4;
                if (t >= firstImpact && !walk.Marked)
                {
                    walk.Marked = true;
                    curbMarks.Add((++nextMark, n.Position + new Point(0, .85), walk.Stopped + firstImpact));
                }
                if (t >= 7)
                {
                    walk.Curb = null;
                    walk.Unwell = false;
                    d.Pose = "stagger";
                }
            }
            else if (age > 8) { walk.Curb = null; walk.Unwell = false; }
        }
        // Never pause in a crossing or while yielding to a driver.
        if (d.Pose == "stagger" && !n.Crossing && n.CourtesyPoint is null && n.WaitingCrossing < 0 &&
            walk.Curb == null && age % 7.4 is > 4.5 and < 5.45)
        {
            d.Pose = "steady";
            d.Progress = (age % 7.4 - 4.5) / .95;
        }
        var narrative = d.Pose switch
        {
            "sick" => "Stepped aside at the curb and was sick after the last round.",
            "recover" => "Catching a breath before walking the rest of the way home.",
            "steady" => "Stopping for a moment to regain balance.",
            "stagger" => "Unsteady after three drinks. Walking home from the Night Owl.",
            _ => "Heading home on foot from the Night Owl."
        };
        var atDoor = n.Node == door && (n.VisitStage == "entering" || n.Position.Distance(d.Target) < .35);
        if (d.LastIntent is not { } previous || previous.Narrative != narrative || previous.Inside != atDoor)
        {
            d.LastIntent = new(d.Kind, narrative, d.Target.X, d.Target.Z, !atDoor, atDoor,
                false, null, null, d.Site, d.Pose, elapsed + 3600, []);
            intelligence!.Assign(n.Id, d.LastIntent);
        }
        return true;
    }

    // Vary stride speed along the collision-tested path. Sideways sway is
    // confined to the rendered torso. The short curb diversion stays on the
    // same sidewalk and rechecks vehicle clearance before each movement.
    private bool StepNightWalk(Neighbor n, ref double dt)
    {
        if (!duties.TryGetValue(n.Id, out var d) || d.WalkHome is not { } walk) return false;
        if (d.Pose is "sick" or "recover" or "steady")
        {
            if (walk.Curb.HasValue) n.Yaw = 0;
            n.State = d.LastIntent!.Narrative;
            return true;
        }
        if (d.Pose == "stagger") dt *= .79 + .24 * Math.Sin(n.Phase * 3.3) + .13 * Math.Cos(n.Phase * 5.1);
        if (walk.Curb is not { } curb) return false;
        var delta = curb - n.Position;
        var next = n.Position + delta.Normalized * Math.Min(delta.Length, n.Pace * dt);
        if (!WalkingBodyClear(n.Position, next, NearbyCars(next, 6), .4)) return true;
        n.Position = next;
        n.Yaw = Math.Atan2(delta.X, delta.Z);
        n.Walking = true;
        n.State = "Stepping aside at the curb";
        return true;
    }
}
