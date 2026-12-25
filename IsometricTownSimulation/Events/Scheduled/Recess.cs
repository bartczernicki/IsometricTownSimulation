using IsometricTownSimulation.Activities;
using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Layouts;
using IsometricTownSimulation.Residents;
using static IsometricTownSimulation.TownSimulation;

namespace IsometricTownSimulation.Events.Scheduled;

/// <summary>
/// Leads the class to Iza’s Playground for the 10 AM recess.
/// Pupils cross in small groups, play for a town hour and return to school.
/// Rain cancels the outing or brings the class back early.
/// </summary>
internal sealed class Recess(TownSimulation town)
{
    private double nextClassReturn, nextClassCrossing;

    internal bool CrossingBlocked => town.Elapsed < nextClassCrossing;
    internal void RecordCrossing() => nextClassCrossing = town.Elapsed + .65;

    /// <summary>
    /// Selects pupils inside the school and assigns paired games, individual activities
    /// or open lawn space. A clock jump past recess restores classroom assignments.
    /// </summary>
    /// <param name="brain">The controller that reserves playground slots and ends skipped activities.</param>
    /// <param name="h">The current town time in fractional hours on the 24-hour clock.</param>
    /// <param name="wet">Whether rain prevents a new outing.</param>
    /// <param name="skipped">Whether a clock jump may have skipped part of the journey.</param>
    internal void Plan(IntelligenceWorld brain, double h, bool wet, bool skipped)
    {
        if (skipped && (h < 10 || h >= 11))
            foreach (var d in town.Schedule.Duties.Values)
                if (d.Kind == "recess")
                {
                    brain.EndRecess(d.Actor);
                    ReturnToClass(d);
                }
        if (!town.Program.Enter("recess", h is >= 10 and < 11) || wet) return;

        nextClassReturn = nextClassCrossing = town.Elapsed;
        var door = town.WalkDetours.NearestWalkNode(DailySchedule.SchoolGate);
        var pupils = new List<Appointment>();
        foreach (var d in town.Schedule.Duties.Values)
        {
            if (d.Kind != "pupil" || !town.Schedule.StillExpected(d)) continue;
            var n = town.Resident(d.Actor);
            if ((skipped || town.Elapsed <= FixedStep) && !n.Crossing && !n.VehicleId.HasValue)
                town.Homes.ArriveDuringClockJump(n, door);
            if (n.VisitStage != "inside" || n.Node != door) continue;
            d.Kind = "recess";
            d.Inside = d.Returning = false;
            d.Guide = -1;
            d.Arrived = -1;
            d.Pose = "";
            d.Started = town.Elapsed;
            // Establish the school appointment before taking a physical
            // reservation, including after a jump straight to 10 AM.
            town.Schedule.DirectToMark(d, n, "Recess! Heading to Iza’s Playground.", false, "hall");
            pupils.Add(d);
        }

        var index = 0;
        foreach (var game in new[] { "catch", "hopscotch" })
        {
            if (pupils.Count - index < 2 || brain.Site(game).Slots.Count != 0) continue;
            var a = pupils[index++];
            var b = pupils[index++];
            a.Guide = b.Actor;
            b.Guide = a.Actor;
            SetMark(a, brain.ReserveRecess(a.Actor, game)!);
            SetMark(b, brain.ReserveRecess(b.Actor, game)!);
        }
        var lawn = 0;
        for (; index < pupils.Count; index++)
        {
            var d = pupils[index];
            var place = brain.ReserveRecess(d.Actor, "play") ?? brain.ReserveRecess(d.Actor, "hall");
            if (place != null) SetMark(d, place);
            else
            {
                // Leave the chalk squares and catch lane clear for the pairs.
                d.Target = new Point(10.05 + lawn % 6 * 1.08, 73.9 + lawn / 6 * 1.05 + (lawn >= 12 ? 1.3 : 0));
                d.Yaw = lawn / 6 % 2 == 0 ? 0 : Math.PI;
                lawn++;
            }
        }

        static void SetMark(Appointment pupil, TownLayout.ActivitySlot place)
        {
            pupil.Target = new(place.X, place.Z);
            // Move the two rows of skipping children onto the grass. Keep
            // the gate and the aisle to the sandbox clear for the rest.
            if (place.Id.StartsWith("hall-", StringComparison.Ordinal))
            {
                var column = place.X == 4.4 ? 6.35 : place.X;
                pupil.Target = place.Yaw == 0 ? new(column + .3, 71.95) : new(column - .3, 72.6);
            }
            pupil.Yaw = place.Yaw;
        }
    }

    /// <summary>
    /// Restores the pupil's classroom assignment, clearing play partners, poses and arrival state.
    /// </summary>
    /// <param name="d">The existing school appointment to redirect to the gate.</param>
    internal static void ReturnToClass(Appointment d)
    {
        d.Kind = "pupil";
        d.Returning = d.Inside = false;
        d.Guide = -1;
        d.Arrived = -1;
        d.Pose = "";
        d.Target = DailySchedule.SchoolGate;
        d.Yaw = Math.PI;
    }

    /// <summary>
    /// Staggers departures, synchronizes playmates' arrival times and sends pupils
    /// back to class in groups when their play hour ends or rain starts.
    /// </summary>
    /// <param name="d">The recess assignment, including partner, play position and return state.</param>
    /// <param name="n">The pupil following the assignment.</param>
    /// <param name="h">The current town time in fractional hours on the 24-hour clock.</param>
    /// <param name="wet">Whether rain requires an early return.</param>
    /// <returns><see langword="true"/> while the assignment remains active, including its transition back to class.</returns>
    internal bool Direct(Appointment d, Resident n, double h, bool wet)
    {
        var brain = town.Brain;
        if (h < 10 || h >= 16) return false;
        d.Pose = "";
        d.Progress = 0;
        // Leave in little groups, with enough time between pupils for the
        // 1.2-second walk through the door. Pause between groups of three.
        d.Inside = !wet && town.Elapsed - d.Started < .72 * d.Slot + .58 * (d.Slot / 3) && n.VisitStage == "inside";
        if (d.Inside) return town.Schedule.DirectToMark(d, n, "Getting ready for recess.", true);
        if (d.Guide >= 0 && (!town.Schedule.Duties.TryGetValue(d.Guide, out var partner) || !town.Schedule.StillExpected(partner) ||
            partner.Kind != "recess" || partner.Returning)) d.Guide = -1;
        if (!d.Returning && (wet || d.Arrived >= 0 && (town.Elapsed - d.Arrived) * TownHoursPerSecond >= 1))
        {
            brain.EndRecess(d.Actor);
            if (!wet) brain.RecallSaturday(d.Actor, "Played at Iza’s Playground during recess.",
                new(Social: -.3, Stimulation: -.5));
            d.Returning = true;
        }
        if (d.Returning)
        {
            // Finish play on time, then wait on the lawn if traffic has
            // backed the line up towards the gate. Keep the aisle free.
            if (d.Target != DailySchedule.SchoolGate && d.Arrived >= 0)
            {
                if (town.Elapsed < nextClassReturn || ReturnLineFull())
                    return town.Schedule.DirectToMark(d, n, "Waiting to walk back to school.", true, "hall");
                nextClassReturn = town.Elapsed + (d.Slot % 3 == 2 ? 1.1 : .55);
            }
            d.Target = DailySchedule.SchoolGate;
            d.Yaw = Math.PI;
            if (!town.Schedule.AtMark(d))
                return town.Schedule.DirectToMark(d, n, "Walking back to Kamila Elementary.", false);
            ReturnToClass(d);
            d.Inside = true;
            return town.Schedule.DirectToMark(d, n, "Returning to class.", true);
        }

        if (d.Arrived < 0)
        {
            if (!town.Schedule.AtMark(d)) return town.Schedule.DirectToMark(d, n, "Walking to Iza’s Playground.", false, "hall");
            if (d.Guide >= 0 && town.Schedule.Duties[d.Guide].Arrived < 0 && !town.Schedule.AtMark(town.Schedule.Duties[d.Guide]))
                return town.Schedule.DirectToMark(d, n, "Waiting for a playmate.", true, "hall");
            d.Arrived = d.Guide >= 0 && town.Schedule.Duties[d.Guide].Arrived >= 0 ? town.Schedule.Duties[d.Guide].Arrived : town.Elapsed;
        }
        // Start the full hour of play only after stepping onto the playground.
        d.Progress = (town.Elapsed - d.Arrived) * TownHoursPerSecond;
        var goal = brain.CurrentGoal(d.Actor);
        if (goal == null || d.Guide == -1 && goal is "catch" or "hopscotch") d.Pose = "skipping";
        else
        {
            var (pose, x, z) = brain.RecessPose(d.Actor, d.Progress);
            d.Pose = pose;
            if (goal != "hall") d.Target = new(x, z);
        }
        return town.Schedule.DirectToMark(d, n, "Playing at Iza’s Playground.", true, goal ?? "hall");
    }

    /// <summary>
    /// Checks for a queue backed up on the playground side of the crossing.
    /// </summary>
    /// <returns><see langword="true"/> if at least eight pupils are returning on that side and one is waiting to cross.</returns>
    private bool ReturnLineFull()
    {
        var waiting = 0;
        var blocked = false;
        foreach (var d in town.Schedule.Duties.Values)
        {
            if (d.Kind != "recess" || !d.Returning || d.Target != DailySchedule.SchoolGate) continue;
            var pupil = town.Resident(d.Actor);
            if (pupil.Crossing || pupil.Position.Z <= town.RoadRow(4)) continue;
            blocked |= pupil.WaitingCrossing >= 0;
            if (++waiting >= 8 && blocked) return true;
        }
        return false;
    }

    /// <summary>
    /// Offsets corner positions so pupils walk in two files while retaining the original crossing nodes
    /// and exact start and end points.
    /// </summary>
    /// <param name="pupil">The pupil whose slot selects the side.</param>
    /// <param name="corner">The original walking-network corner.</param>
    /// <returns>The adjusted position used for movement through the corner.</returns>
    internal Point RecessCorner(Resident pupil, Point corner)
    {
        var side = town.Schedule.Duties[pupil.Id].Slot % 2 == 0 ? .36 : -.36;
        return corner + new Point(side, corner.Z < town.RoadRow(4) ? -side : side);
    }

    /// <summary>
    /// Limits a pupil's stride behind nearby classmates while keeping pupils moving in a crossing.
    /// </summary>
    /// <param name="pupil">The pupil taking the step.</param>
    /// <param name="direction">The intended walking direction toward the next path node.</param>
    /// <param name="step">The proposed walking distance for this step.</param>
    /// <returns>The permitted distance, at least 62 percent of the proposed step while crossing.</returns>
    internal double ClassStep(Resident pupil, Point direction, double step)
    {
        // Once off the sidewalk the children fan out to individual play spots.
        var curb = town.RoadRow(4) + TownLayout.SidewalkOffset;
        var joining = pupil.Position.Z > curb + .45 && town.WalkPosition(pupil.Path[0]).Z <= curb;
        if (pupil.Position.Z > curb + .45 && !joining && Math.Abs(direction.X) < .99) return step;
        var fraction = 1d;
        // Compare progress along the sidewalk, even as the two files
        // gradually merge on the way from the corner to the school door.
        var alongX = Math.Abs(direction.X) >= Math.Abs(direction.Z);
        var sign = Math.Sign(alongX ? direction.X : direction.Z);
        foreach (var other in town.Society.NearbyResidents(pupil.Position, 1.3))
        {
            if (other == pupil || other.Activity is not ("recess" or "pupil") ||
                other.VisitStage == "inside" || other.Activity == "pupil" && other.VisitStage != "entering") continue;
            var offset = other.Position - pupil.Position;
            var ahead = (alongX ? offset.X : offset.Z) * sign;
            var across = Math.Abs(alongX ? offset.Z : offset.X);
            if (ahead < 0 || ahead == 0 && pupil.Id < other.Id || ahead > 1.25 || across >= .68) continue;
            if (other.Activity == "recess" && other.Node != pupil.Path[0] && !(joining && other.Position.Z <= curb + .45))
            {
                // Ignore children who are playing or leaving on a different path.
                if (other.Path.Count == 0) continue;
                var heading = town.WalkPosition(other.Path[0]) - other.Position;
                if ((alongX ? heading.X : heading.Z) * sign <= .01) continue;
            }
            // Slow down behind a classmate, especially if the line has stopped
            // for a car. Never stop a pupil already committed to a crossing.
            var gap = ahead - Math.Sqrt(.68 * .68 - across * across);
            fraction = Math.Min(fraction, Math.Clamp(gap / .4, pupil.Crossing ? .62 : 0, 1));
        }
        return step * fraction;
    }
}
