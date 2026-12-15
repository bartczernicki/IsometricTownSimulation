using Americana.Simulation.Intelligence;

namespace Americana.Simulation;

public sealed partial class TownSimulation
{
    public sealed record GroundMark(int Id, double X, double Z, double Opacity);
    private readonly List<(int Id, Point Spot, double Impact)> curbMarks = [];
    private const double MarkLifetime = 4 / TownHoursPerSecond, MarkFade = .5 / TownHoursPerSecond;
    // Both rows are on the same block as the club. The longer body marks
    // leave a continuous lane along the shops and gaps at both entrances.
    private static readonly double[] CurbOffsets = [-2.08, 1.86];
    private static readonly double[] RestOffsets = [-4.33, 3.98, 7.77, 11.38, 17, 20.87];
    private const double RestHalfLength = 2, RestHalfWidth = .68;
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

    // Closing behavior and observed counter service are independent.
    private readonly SeededRandom closingRandom;
    private const double Stumble = 1.35, Fall = 1.1, SitUp = 2.8, Balance = 1.05;

    private void PlanClosingCrowd(bool staged)
    {
        closingPlanned = true;
        var guests = duties.Values.Where(IsClosingGuest).OrderBy(d => closingRandom.Next()).ToArray();
        closingGuests.UnionWith(guests.Select(d => d.Actor));
        if (guests.Length == 0) return;
        int RoundShare(double share) => (int)(share + closingRandom.Next());
        var count = RoundShare(guests.Length * closingRandom.Between(.5, .9));
        var min = (guests.Length + 1) / 2;
        var max = guests.Length * 9 / 10;
        if (min <= max) count = Math.Clamp(count, min, max);
        var severe = RoundShare(count / 2.0);
        for (var i = 0; i < guests.Length; i++)
        {
            var visit = guests[i].Visit!;
            visit.ClosingUnsteady = i < count;
            visit.StagedClosing = staged;
            if (i < severe) visit.SleepDuration = closingRandom.Between(2, 5) / TownHoursPerSecond;
        }
    }

    private enum NightStop { None, Sick, Sleep }

    private sealed class NightWalk(Visit visit, bool ordinarySickness, int firstRest)
    {
        public readonly int CompletedRounds = visit.Drinks;
        public readonly bool Staged = visit.StagedClosing;
        public readonly bool FromClosing = visit.ClosingUnsteady.HasValue;
        public readonly double SleepDuration = visit.SleepDuration;
        public readonly int FirstRest = firstRest;
        public bool Severe => SleepDuration > 0;
        public NightStop NextStop = visit.SleepDuration > 0 || ordinarySickness ? NightStop.Sick : NightStop.None;
        public bool Marked, PastNoon;
        public double Outside = -1, Stopped = -1;
        public Point? Curb;
    }

    // The reverse aisle walk has reached the inside of the door. Give this
    // visitor a separate walking appointment before freeing the bar stool.
    // The house planner and car controller cannot claim them until they arrive.
    private bool StartWalkHome(IntelligenceWorld brain, Appointment old)
    {
        if (old.Visit is not { Building.Id: Club, Leaving: true, Leg: < 0 } visit ||
            !(visit.ClosingUnsteady ?? visit.Drinks == 3) || old.Actor >= population || !brain.Assigned(old.Actor)) return false;
        var guest = neighbors[old.Actor];
        var ordinarySickness = visit.ClosingUnsteady == null && nightDepartures++ % 5 == 0 &&
            !duties.Values.Any(d => d.WalkHome is { NextStop: NightStop.Sick });
        var walk = Book(guest, "nightwalk", $"bed-{guest.Id}", walks[homes[guest.Id].Door].Position)!;
        walk.WalkHome = new(visit, ordinarySickness,
            visit.SleepDuration > 0 ? (int)(closingRandom.Next() * RestOffsets.Length) : 0);
        return DirectWalkHome(walk, guest, walk.WalkHome);
    }

    private Point? FindCurb(Neighbor guest, NightWalk walk)
    {
        var door = venues[0].Doorstep;
        var lyingDown = walk.NextStop == NightStop.Sleep;
        var offsets = lyingDown ? RestOffsets : CurbOffsets;
        var first = lyingDown ? walk.FirstRest : nextMark;
        for (var i = 0; i < offsets.Length; i++)
        {
            var dx = offsets[(first + i) % offsets.Length];
            var curb = door + new Point(dx, lyingDown ? .76 : .44);
            var span = new Point(lyingDown ? 1.32 : 0, 0);
            if (!ClearScenePath(curb - span, curb + span) || !ClearScenePath(new(curb.X, door.Z), curb) ||
                NearbyResidents(curb, 3).Any(n => n != guest && n.VisitStage == "" && n.VehicleId == null &&
                    (lyingDown ? SegmentRectangle(n.Position - curb, n.Position - curb, RestHalfLength, RestHalfWidth) :
                        n.Position.Distance(curb) < .85))) continue;
            if (duties.Values.Any(d => d.WalkHome?.Curb == curb)) continue;
            return curb;
        }
        return null;
    }

    private bool DirectWalkHome(Appointment d, Neighbor n, NightWalk walk)
    {
        var door = homes[n.Id].Door;
        walk.PastNoon |= ClockHour >= 12;
        if (d.LastIntent != null && !ReferenceEquals(d.LastIntent, intelligence!.GetCurrentIntent(n.Id))) return false;
        if (n.Node == door && n.VisitStage == "inside") return false;
        if (n.VisitStage == "" && walk.Outside < 0) walk.Outside = elapsed;
        var age = walk.Outside < 0 ? 0 : elapsed - walk.Outside;
        d.Progress = 0;
        d.Pose = walk.Outside < 0 ? "" : "stagger";
        if (walk.Outside >= 0 && walk.NextStop != NightStop.None)
        {
            walk.Curb ??= FindCurb(n, walk);
            if (walk.Curb is { } curb && walk.Stopped < 0 && n.Position.Distance(curb) < .02)
                walk.Stopped = elapsed;
            if (walk.Stopped >= 0)
            {
                var ageAtStop = elapsed - walk.Stopped;
                if (walk.NextStop == NightStop.Sick) Sickness(d, n, walk, ageAtStop);
                else SidewalkSleep(d, n, walk, ageAtStop);
            }
        }
        // Ordinary three-round walks can still pause briefly to catch a stumble.
        if (!walk.FromClosing && walk.NextStop == NightStop.None && d.Pose == "stagger" && !n.Crossing &&
            n.CourtesyPoint is null && n.WaitingCrossing < 0 && age % 7.4 is > 4.5 and < 5.45)
        {
            d.Pose = "steady";
            d.Progress = (age % 7.4 - 4.5) / .95;
        }
        var narrative = d.Pose switch
        {
            "sick" => "Stepped aside and was sick at the curb outside Ott’s Bar.",
            "recover" => "Catching a breath before walking on.",
            "steady" => "Stopping for a moment to regain balance.",
            "collapse" => "Losing balance after last call at Ott’s Bar.",
            "passedout" => "Passed out on the sidewalk outside Ott’s Bar.",
            "sittingup" => "Sitting up and trying to get back on my feet.",
            "stagger" when walk.NextStop != NightStop.None && walk.Curb == null => "Waiting for a clear spot at the curb.",
            "stagger" => "Unsteady on the walk home from Ott’s Bar.",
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

    private void Sickness(Appointment d, Neighbor n, NightWalk walk, double age)
    {
        d.Pose = age < 4 ? "sick" : "recover";
        d.Progress = age < 4 ? age / 4 : (age - 4) / 3;
        // Match the first droplet's impact in the four-second animation.
        const double firstImpact = .39 * 4;
        if (age >= firstImpact && !walk.Marked)
        {
            walk.Marked = true;
            curbMarks.Add((++nextMark, n.Position + new Point(0, .85), walk.Stopped + firstImpact));
        }
        if (age < 7) return;
        walk.NextStop = walk.Severe ? NightStop.Sleep : NightStop.None;
        walk.Curb = null;
        walk.Stopped = -1;
        d.Pose = "stagger";
        d.Progress = 0;
    }

    private void SidewalkSleep(Appointment d, Neighbor n, NightWalk walk, double age)
    {
        var asleep = age - Stumble - Fall;
        var awake = asleep - walk.SleepDuration;
        if (age < Stumble) { d.Pose = "steady"; d.Progress = age / Stumble; }
        else if (asleep < 0) { d.Pose = "collapse"; d.Progress = (age - Stumble) / Fall; }
        else if (awake < 0) { d.Pose = "passedout"; d.Progress = asleep / walk.SleepDuration; }
        else if (awake < SitUp) { d.Pose = "sittingup"; d.Progress = awake / SitUp; }
        else if (awake < SitUp + Balance) { d.Pose = "steady"; d.Progress = (awake - SitUp) / Balance; }
        else
        {
            walk.NextStop = NightStop.None;
            walk.Curb = null;
            walk.Stopped = -1;
            intelligence!.RecallSaturday(n.Id, "Woke up on the sidewalk outside Ott’s Bar.", new NeedDelta(Comfort: .16));
        }
    }

    // Vary stride speed without swaying outside the collision-tested path.
    private bool StepNightWalk(Neighbor n, ref double dt)
    {
        if (!duties.TryGetValue(n.Id, out var d) || d.WalkHome is not { } walk) return false;
        if (d.Pose is "sick" or "recover" or "steady" or "collapse" or "passedout" or "sittingup")
        {
            if (walk.Curb is { } spot)
                n.Yaw = walk.NextStop == NightStop.Sleep ? Math.CopySign(Math.PI / 2, spot.X - venues[0].Doorstep.X) : 0;
            n.State = d.LastIntent!.Narrative;
            return true;
        }
        if (d.Pose == "stagger") dt *= .79 + .24 * Math.Sin(n.Phase * 3.3) + .13 * Math.Cos(n.Phase * 5.1);
        if (walk.NextStop == NightStop.None) return false;
        if (walk.Curb is { } curb)
        {
            var lane = venues[0].Doorstep.Z;
            var via = Math.Abs(n.Position.X - curb.X) < .01 ? curb :
                new Point(Math.Abs(n.Position.Z - lane) > .01 ? n.Position.X : curb.X, lane);
            StepAlongFrontage(n, via, dt, walk.NextStop == NightStop.Sick ? "Stepping aside at the curb" : "Walking farther along the sidewalk");
        }
        else
        {
            var door = venues[0].Doorstep;
            var wait = walk.NextStop == NightStop.Sick ? door + new Point(n.Id % 2 == 0 ? 1 + .2 * (n.Id % 3) : -1 - .2 * (n.Id % 3), 0)
                : new Point(n.Position.X, door.Z);
            StepAlongFrontage(n, wait, dt, d.LastIntent!.Narrative);
        }
        return true;
    }

    private void StepAlongFrontage(Neighbor n, Point target, double dt, string state)
    {
        var delta = target - n.Position;
        var next = n.Position + delta.Normalized * Math.Min(delta.Length, dt * n.WalkingPace);
        n.State = state;
        if (delta.Length < .001 || !ClearScenePath(n.Position, next) || SleeperBlocks(n, next)) return;
        n.Position = next;
        n.Yaw = Math.Atan2(delta.X, delta.Z);
        n.Walking = true;
    }

    private bool SleeperBlocks(Neighbor n, Point target)
    {
        var door = venues[0].Doorstep;
        if (n.Position.X < door.X - 7 || n.Position.X > door.X + 24 || Math.Abs(n.Position.Z - door.Z) > 3) return false;
        return duties.Values.Any(d => d.Actor != n.Id && d.Actor < population &&
            d.WalkHome is { NextStop: NightStop.Sleep, Curb: { } spot } &&
            SegmentRectangle(n.Position - spot, target - spot, RestHalfLength, RestHalfWidth));
    }

    // Leave the curb-side row to the bodies, then resume the original path.
    private bool SkirtSleeper(Neighbor n, Point target, double dt)
    {
        if (!SleeperBlocks(n, target)) return false;
        var lane = venues[0].Doorstep.Z;
        var via = new Point(Math.Abs(n.Position.Z - lane) >= .02 ? n.Position.X : target.X, lane);
        StepAlongFrontage(n, via, dt, "Stepping around a sleeping neighbor");
        return true;
    }
}
