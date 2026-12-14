using Americana.Simulation.Intelligence;

namespace Americana.Simulation;

public sealed partial class TownSimulation
{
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
        d.Inside = !wet && elapsed - d.Started < .28 * d.Slot && n.VisitStage == "inside";
        if (d.Inside) return DirectToMark(d, n, "Getting ready for recess.", true);
        if (d.Guide >= 0 && (!duties.TryGetValue(d.Guide, out var partner) || !StillExpected(partner) ||
            partner.Kind != "recess" || partner.Returning)) d.Guide = -1;
        if (!d.Returning && (wet || d.Arrived >= 0 && (elapsed - d.Arrived) * TownHoursPerSecond >= 1))
        {
            brain.EndRecess(d.Actor);
            if (!wet) brain.RecallSaturday(d.Actor, "Played at Iza’s Playground during recess.",
                new(Social: -.3, Stimulation: -.5));
            d.Returning = true;
            d.Target = SchoolGate;
            d.Yaw = Math.PI;
        }
        if (d.Returning)
        {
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
            d.Target = new(x, z);
        }
        return DirectToMark(d, n, "Playing at Iza’s Playground.", true, goal ?? "hall");
    }
}
