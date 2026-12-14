using Americana.Simulation.Intelligence;

namespace Americana.Simulation;

public sealed partial class TownSimulation
{
    public sealed record GroundMark(int Id, double X, double Z, double Opacity);
    private readonly List<(int Id, Point Spot, double Impact)> curbMarks = [];
    private const double MarkLifetime = 4 / TownHoursPerSecond, MarkFade = .5 / TownHoursPerSecond;
    private static readonly double[] CurbOffsets = [-2.8, 2.8, -4.1, 4.1];
    private static readonly double[] RestOffsets = [-5.3, 5.3];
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
        ["Sipping a first glass at the counter.", "Taking a second round slowly.", "Finishing a third glass at Ott’s Bar."];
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
            if (visit.Drinks >= 3 ||
                intelligence.Residents[d.Actor].Appearance!.Category == "child") continue;
            // Diners and dancers share the last rounds at their tables.
            // Their sips take the same simulation time as a counter drink.
            if (visit.Station.Task != "toast")
            {
                if (!dayCycle || hour is < 1 or >= 2 || visit.Station.Task is not ("supper" or "swingdance")) continue;
                if (visit.ServedAt < 0 && elapsed >= visit.FinishedAt + 4 + d.Slot % 3 &&
                    duties.Values.Any(b => b.Pose == "bartender" && b.Arrived >= 0))
                    visit.ServedAt = elapsed;
                if (visit.ServedAt < 0) continue;
            }
            if (visit.ServedAt >= 0)
            {
                if (elapsed - visit.ServedAt < DrinkDuration) continue;
                visit.ServedAt = -1;
                visit.FinishedAt = elapsed;
                visit.Drinks++;
                if (visit.Drinks == 3)
                    intelligence.RecallSaturday(d.Actor, "Finished three rounds at Ott’s Bar and decided to walk home.",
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

    // Roll once as the bar closes, independently of the town's traffic and
    // social draws. Only adults who actually finished all three rounds qualify.
    private readonly SeededRandom closingRandom;
    private const double Stumble = 1.35, Fall = 1.1, SitUp = 2.8, Balance = 1.05;

    private void PlanClosingCrowd()
    {
        var guests = duties.Values.Where(d => d.Actor < population && d.Site == Club && d.Slot >= 2 &&
            d.Visit is { Leaving: false } && neighbors[d.Actor].VisitStage == "inside" &&
            intelligence!.Assigned(d.Actor)).ToArray();
        var roll = closingRandom.Next();
        // Stochastic rounding gives seven or eight of ten, also for smaller crowds.
        var target = (int)(guests.Length * .75 + closingRandom.Next());
        var selected = guests.Where(d => d.Visit!.Drinks == 3).OrderBy(_ => closingRandom.Next()).Take(target).ToArray();
        foreach (var d in guests) d.Visit!.Stagger = selected.Contains(d);
        var count = selected.Length;
        var sleepers = roll < .5 ? 0 : Math.Min(count, roll < .75 ? 1 : 2);
        var sick = count <= 2 ? 0 : Math.Min(count - sleepers, (int)(count / 3.0 + closingRandom.Next()));
        for (int i = 0; i < sleepers; i++)
            selected[i].Visit!.SleepDuration = closingRandom.Between(3, 4) / TownHoursPerSecond;
        for (int i = sleepers; i < sleepers + sick; i++) selected[i].Visit!.Sick = true;
    }

    private sealed class NightWalk(bool unwell, double sleepDuration)
    {
        public bool Unwell = unwell, Marked, Woke;
        public double SleepDuration = sleepDuration;
        public double Outside = -1, Stopped = -1;
        public Point? Curb;
    }

    // The reverse aisle walk has reached the inside of the door. Give this
    // visitor a separate walking appointment before freeing the bar stool.
    // The house planner and car controller cannot claim them until they arrive.
    private bool StartWalkHome(IntelligenceWorld brain, Appointment old)
    {
        if (old.Visit is not { Drinks: 3, Stagger: not false, Leaving: true, Leg: < 0 } || old.Actor >= population ||
            !brain.Assigned(old.Actor)) return false;
        var guest = neighbors[old.Actor];
        var unwell = old.Visit.Sick || old.Visit.Stagger == null && nightDepartures++ % 5 == 0 &&
            !duties.Values.Any(d => d.WalkHome is { Unwell: true });
        var walk = Book(guest, "nightwalk", $"bed-{guest.Id}", walks[homes[guest.Id].Door].Position)!;
        walk.WalkHome = new(unwell, old.Visit.SleepDuration);
        return DirectWalkHome(walk, guest, walk.WalkHome);
    }

    private Point? FindCurb(Neighbor guest, bool lyingDown)
    {
        var door = venues[0].Doorstep;
        var offsets = lyingDown ? RestOffsets : CurbOffsets;
        var first = lyingDown ? (int)(closingRandom.Next() * offsets.Length) : nextMark;
        for (var i = 0; i < offsets.Length; i++)
        {
            var dx = offsets[(first + i) % offsets.Length];
            var curb = door + new Point(dx, lyingDown ? .76 : .44);
            var span = new Point(lyingDown ? 1.32 : 0, 0);
            if (OnRoad(curb) || !WalkingBodyClear(door, curb, NearbyCars(door, 10), .5) ||
                !ClearScenePath(curb - span, curb + span) ||
                NearbyResidents(curb, 3).Any(n => n != guest && n.VisitStage == "" && n.VehicleId == null &&
                    SceneClearance(curb - span, curb + span, n.Position) < (lyingDown ? .73 : 1.15))) continue;
            // Reserve the approach as well as the resting place. The two
            // departures in a pair may reach the door on the same tick.
            if (duties.Values.Any(d => d.WalkHome?.Curb is { } other &&
                (other.X - door.X) * dx > 0 && (lyingDown || other.Distance(curb) < 2.25))) continue;
            return curb;
        }
        return null;
    }

    private bool DirectWalkHome(Appointment d, Neighbor n, NightWalk walk)
    {
        var door = homes[n.Id].Door;
        if (n.Node == door && n.VisitStage == "inside") return false;
        if (n.VisitStage == "" && walk.Outside < 0) walk.Outside = elapsed;
        var age = walk.Outside < 0 ? 0 : elapsed - walk.Outside;
        d.Progress = 0;
        d.Pose = walk.Outside < 0 ? "" : "stagger";
        if (walk.Unwell && walk.Outside >= 0 && walk.Curb == null && (walk.Curb = FindCurb(n, false)) == null)
        {
            // Keep the turn while another patron finishes on either side.
            d.Pose = "steady";
            d.Progress = age % 1.5 / 1.5;
        }
        // Give the previous pair time to clear the curb. With both sides
        // still occupied, continue home instead of falling in the doorway.
        if (walk.Outside >= 0 && walk.SleepDuration > 0 && walk.Curb == null && !walk.Woke)
        {
            if (age >= 6) walk.SleepDuration = 0;
            else if ((walk.Curb = FindCurb(n, true)) == null)
            {
                d.Pose = "steady";
                d.Progress = age % 1.5 / 1.5;
            }
        }
        if (walk.Curb is { } curb)
        {
            if (walk.Stopped < 0 && n.Position.Distance(curb) < .03) walk.Stopped = elapsed;
            if (walk.Stopped >= 0 && walk.SleepDuration > 0)
            {
                var t = elapsed - walk.Stopped;
                var asleep = t - Stumble - Fall;
                var awake = asleep - walk.SleepDuration;
                if (t < Stumble) { d.Pose = "steady"; d.Progress = t / Stumble; }
                else if (asleep < 0) { d.Pose = "collapse"; d.Progress = (t - Stumble) / Fall; }
                else if (awake < 0) { d.Pose = "passedout"; d.Progress = asleep / walk.SleepDuration; }
                else if (awake < SitUp) { d.Pose = "sittingup"; d.Progress = awake / SitUp; }
                else if (awake < SitUp + Balance) { d.Pose = "steady"; d.Progress = (awake - SitUp) / Balance; }
                else
                {
                    walk.Curb = null;
                    walk.Woke = true;
                    d.Pose = "stagger";
                    intelligence!.RecallSaturday(n.Id, "Woke up on the sidewalk outside Ott’s Bar.", new NeedDelta(Comfort: .16));
                }
            }
            else if (walk.Stopped >= 0)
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
            else if (!walk.Unwell && age > 19)
            {
                walk.Curb = null;
                walk.Unwell = false;
                walk.SleepDuration = 0;
            }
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
            "collapse" => "Losing balance after last call at Ott’s Bar.",
            "passedout" => "Passed out on the sidewalk outside Ott’s Bar.",
            "sittingup" => "Sitting up and trying to get back on my feet.",
            "stagger" => "Unsteady after three drinks. Walking home from Ott’s Bar.",
            _ => "Heading home on foot from Ott’s Bar."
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
        if (d.Pose is "sick" or "recover" or "steady" or "collapse" or "passedout" or "sittingup")
        {
            if (walk.Curb is { } spot)
                n.Yaw = walk.SleepDuration > 0 ? Math.CopySign(Math.PI / 2, spot.X - venues[0].Doorstep.X) : 0;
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

    // Bodies lie parallel to the curb. Walk along the shop side of that
    // short stretch, then resume the original route without moving its nodes.
    private bool SkirtSleeper(Neighbor n, Point target, double dt)
    {
        var door = venues[0].Doorstep;
        if (Math.Abs(n.Position.Z - door.Z) > 1.7 || Math.Abs(n.Position.X - door.X) > 8) return false;
        foreach (var d in duties.Values)
        {
            if (d.Actor == n.Id || d.WalkHome is not { SleepDuration: > 0, Curb: { } spot }) continue;
            var offset = n.Position - spot;
            if (Math.Abs(offset.X) > 3.1 || !SegmentRectangle(offset, target - spot, 1.6, .7)) continue;
            var heading = Math.Sign(target.X - n.Position.X);
            var x = Math.Abs(offset.X) > 1.7 && offset.Z > -.7 ? Math.CopySign(1.7, offset.X) : 1.7 * heading;
            var via = new Point(spot.X + x, door.Z);
            var step = via - n.Position;
            if (step.Length < .01 || !ClearScenePath(n.Position, via)) continue;
            n.Walking = true;
            n.Position += step.Normalized * Math.Min(step.Length, dt * n.WalkingPace);
            n.Yaw = Math.Atan2(step.X, step.Z);
            n.State = "Stepping around a sleeping neighbor";
            return true;
        }
        return false;
    }
}
