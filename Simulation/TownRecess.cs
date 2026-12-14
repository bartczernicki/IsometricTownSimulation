using Americana.Simulation.Intelligence;

namespace Americana.Simulation;

public sealed partial class TownSimulation
{
    private double nextClassReturn, nextClassCrossing;

    private void PlanRecess(IntelligenceWorld brain, double h, bool wet, bool skipped)
    {
        if (skipped && (h < 10 || h >= 11))
            foreach (var d in duties.Values)
                if (d.Kind == "recess")
                {
                    brain.EndRecess(d.Actor);
                    ReturnToClass(d);
                }
        if (!Enter("recess", h is >= 10 and < 11) || wet) return;

        nextClassReturn = nextClassCrossing = elapsed;
        var door = NearestWalkNode(SchoolGate);
        var pupils = new List<Appointment>();
        foreach (var d in duties.Values)
        {
            if (d.Kind != "pupil" || !StillExpected(d)) continue;
            var n = neighbors[d.Actor];
            if ((skipped || elapsed <= FixedStep) && !n.Crossing && !n.VehicleId.HasValue)
                ArriveDuringClockJump(n, door);
            if (n.VisitStage != "inside" || n.Node != door) continue;
            d.Kind = "recess";
            d.Inside = d.Returning = false;
            d.Guide = -1;
            d.Arrived = -1;
            d.Pose = "";
            d.Started = elapsed;
            // Establish the school appointment before taking a physical
            // reservation, including after a jump straight to 10 AM.
            DirectToMark(d, n, "Recess! Heading to Iza’s Playground.", false, "hall");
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

    private static void ReturnToClass(Appointment d)
    {
        d.Kind = "pupil";
        d.Returning = d.Inside = false;
        d.Guide = -1;
        d.Arrived = -1;
        d.Pose = "";
        d.Target = SchoolGate;
        d.Yaw = Math.PI;
    }

    private bool DirectRecess(Appointment d, Neighbor n, double h, bool wet)
    {
        var brain = intelligence!;
        if (h < 10 || h >= 16) return false;
        d.Pose = "";
        d.Progress = 0;
        // Leave in little groups, with enough time between pupils for the
        // 1.2-second walk through the door. Pause between groups of three.
        d.Inside = !wet && elapsed - d.Started < .72 * d.Slot + .58 * (d.Slot / 3) && n.VisitStage == "inside";
        if (d.Inside) return DirectToMark(d, n, "Getting ready for recess.", true);
        if (d.Guide >= 0 && (!duties.TryGetValue(d.Guide, out var partner) || !StillExpected(partner) ||
            partner.Kind != "recess" || partner.Returning)) d.Guide = -1;
        if (!d.Returning && (wet || d.Arrived >= 0 && (elapsed - d.Arrived) * TownHoursPerSecond >= 1))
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
            if (d.Target != SchoolGate && d.Arrived >= 0)
            {
                if (elapsed < nextClassReturn || ReturnLineFull())
                    return DirectToMark(d, n, "Waiting to walk back to school.", true, "hall");
                nextClassReturn = elapsed + (d.Slot % 3 == 2 ? 1.1 : .55);
            }
            d.Target = SchoolGate;
            d.Yaw = Math.PI;
            if (!AtMark(d))
                return DirectToMark(d, n, "Walking back to Kamila Elementary.", false);
            ReturnToClass(d);
            d.Inside = true;
            return DirectToMark(d, n, "Returning to class.", true);
        }

        if (d.Arrived < 0)
        {
            if (!AtMark(d)) return DirectToMark(d, n, "Walking to Iza’s Playground.", false, "hall");
            if (d.Guide >= 0 && duties[d.Guide].Arrived < 0 && !AtMark(duties[d.Guide]))
                return DirectToMark(d, n, "Waiting for a playmate.", true, "hall");
            d.Arrived = d.Guide >= 0 && duties[d.Guide].Arrived >= 0 ? duties[d.Guide].Arrived : elapsed;
        }
        // Start the full hour of play only after stepping onto the playground.
        d.Progress = (elapsed - d.Arrived) * TownHoursPerSecond;
        var goal = brain.CurrentGoal(d.Actor);
        if (goal == null || d.Guide == -1 && goal is "catch" or "hopscotch") d.Pose = "skipping";
        else
        {
            var (pose, x, z) = brain.RecessPose(d.Actor, d.Progress);
            d.Pose = pose;
            if (goal != "hall") d.Target = new(x, z);
        }
        return DirectToMark(d, n, "Playing at Iza’s Playground.", true, goal ?? "hall");
    }

    private bool ReturnLineFull()
    {
        var waiting = 0;
        var blocked = false;
        foreach (var d in duties.Values)
        {
            if (d.Kind != "recess" || !d.Returning || d.Target != SchoolGate) continue;
            var pupil = neighbors[d.Actor];
            if (pupil.Crossing || pupil.Position.Z <= RoadZ[4]) continue;
            blocked |= pupil.WaitingCrossing >= 0;
            if (++waiting >= 8 && blocked) return true;
        }
        return false;
    }

    // Spread across the pavement and the marked crossing. Keep the original
    // graph nodes for crossing admission and the exact targets at both ends.
    private Point RecessCorner(Neighbor pupil, Point corner)
    {
        var side = duties[pupil.Id].Slot % 2 == 0 ? .36 : -.36;
        return corner + new Point(side, corner.Z < RoadZ[4] ? -side : side);
    }

    private double ClassStep(Neighbor pupil, Point direction, double step)
    {
        // Once off the sidewalk the children fan out to individual play spots.
        var curb = RoadZ[4] + TownLayout.SidewalkOffset;
        var joining = pupil.Position.Z > curb + .45 && walks[pupil.Path[0]].Position.Z <= curb;
        if (pupil.Position.Z > curb + .45 && !joining && Math.Abs(direction.X) < .99) return step;
        var fraction = 1d;
        // Compare progress along the sidewalk, even as the two files
        // gradually merge on the way from the corner to the school door.
        var alongX = Math.Abs(direction.X) >= Math.Abs(direction.Z);
        var sign = Math.Sign(alongX ? direction.X : direction.Z);
        foreach (var other in NearbyResidents(pupil.Position, 1.3))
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
                var heading = walks[other.Path[0]].Position - other.Position;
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
