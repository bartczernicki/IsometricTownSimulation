using Americana.Simulation.Intelligence;

namespace Americana.Simulation;

public sealed partial class TownSimulation
{
    private sealed class Guest(int id, Point mark)
    {
        public readonly int Id = id;
        public readonly Point Mark = mark;
        public bool Arrived;
    }

    private sealed class Gathering(string title, Point center, double invited)
    {
        public readonly string Title = title;
        public readonly Point Center = center;
        public readonly double Invited = invited;
        public readonly List<Guest> Members = [];
        public TownEvent? Incident;
        public bool Shared;
    }

    private readonly List<(string Title, Point Origin, bool Station)> invitations = [];
    private readonly List<Gathering> gatherings = [];

    // Tuck the conversation into the inside of a block. Keep both axes of
    // the sidewalk grid and the last leg of each entrance free for walkers.
    private static double Inset(double p, double[] roads)
    {
        foreach (var road in roads)
            if (Math.Abs(p - road) < 7.1) return road + Math.CopySign(7.1, p - road);
        return p;
    }

    private bool ChatSpot(Point center, Point mark)
    {
        if (!StandingRoom(mark) || !ClearScenePath(center, mark) ||
            TownLayout.ParkPlantings.Any(t => mark.Distance(new(t.X, t.Z)) < 1) ||
            TownLayout.StreetHydrants.Any(t => mark.Distance(new(t.X, t.Z)) < 1) ||
            TownLayout.ParkedScenery.Any(c => mark.Distance(new(c.X, c.Z)) < 3)) return false;
        foreach (var door in walks)
            if (door.Entrance && SceneClearance(door.Position, door.Position + door.Outward * 3, mark) < 1.3)
                return false;
        return true;
    }

    private void InviteNeighbors(IntelligenceWorld brain, string title, Point origin, bool station)
    {
        var available = neighbors.Take(population).Where(n =>
            n.Role == "walker" && brain.Residents[n.Id].Appearance?.Category != "child" &&
            n.VisitStage == "" && !n.Crossing && n.WaitingCrossing < 0 && n.State != "Waiting to cross" &&
            !n.VehicleId.HasValue && !n.CourtesyPoint.HasValue && !n.ReturningToCurb &&
            !duties.ContainsKey(n.Id) && !diners.ContainsKey(n.Id) && brain.CanAttend(n.Id) &&
            !brain.GetCurrentIntent(n.Id).WantsVehicle && !OnRoad(n.Position)).ToArray();
        if (available.Length < 3) return;

        // The platform has a low roof and a narrow deck. Meet beside its
        // center, away from the benches and the path to the train.
        IEnumerable<Point> centers = station ? [new(-35, -47.89), new(-31, -47.89)] :
            available.Select(n => new Point(Inset(n.Position.X, RoadX), Inset(n.Position.Z, RoadZ)))
                .Prepend(new(Inset(origin.X, RoadX), Inset(origin.Z, RoadZ)))
                .Where(p => Math.Abs(p.X) < RoadX[^1] && p.Z > RoadZ[0] && p.Z < RoadZ[^1] &&
                    !(p.X > 24 && p.Z is > 24 and < 38))
                .Distinct().OrderBy(p => p.Distance(origin));
        foreach (var center in centers)
        {
            if (gatherings.Any(g => center.Distance(g.Center) < 6) ||
                brain.Events.Any(e => e is { Kind: "fight", Resolved: false } && center.Distance(new(e.X, e.Z)) < 6))
                continue;
            var locals = available.Where(n => n.Position.Distance(center) < 10 && !CrossesRoad(n.Position, center))
                .OrderBy(n => n.Position.Distance(center)).Take(8).ToArray();
            if (locals.Length < 3) continue;

            var group = new Gathering(title, center, elapsed);
            Point[] offsets = station ? [new(-.92, -.49), new(.8, -.49), new(.93, .49), new(-.79, .49)] :
                [new(-.81, -.65), new(.68, -.83), new(.81, .72), new(-.67, .84)];
            var marks = offsets.Select(o => center + o).Where(m => ChatSpot(center, m)).ToList();
            if (marks.Count < 3) continue;
            foreach (var n in locals)
            {
                var mark = marks.MinBy(m => n.Position.Distance(m));
                if (!ClearScenePath(n.Position, mark) || CutsThroughLot(n.Position, mark)) continue;
                group.Members.Add(new(n.Id, mark));
                marks.Remove(mark);
                if (marks.Count == 0) break;
            }
            if (group.Members.Count < 3) continue;
            gatherings.Add(group);
            foreach (var guest in group.Members)
            {
                ResetJourney(neighbors[guest.Id]);
                brain.Assign(guest.Id, new("gathering", "Walking over to join the neighbors.", guest.Mark.X,
                    guest.Mark.Z, true, false, false, null, null, null, "", elapsed + 20, []));
            }
            return;
        }
    }

    private void UpdateGatherings(IntelligenceWorld brain, bool refreshOnly = false)
    {
        if (!refreshOnly)
        {
            foreach (var request in invitations)
                InviteNeighbors(brain, request.Title, request.Origin, request.Station);
            invitations.Clear();
        }
        for (var i = gatherings.Count - 1; i >= 0; i--)
        {
            var group = gatherings[i];
            var members = group.Members;
            for (var j = members.Count - 1; j >= 0; j--)
            {
                var guest = members[j];
                var n = neighbors[guest.Id];
                var owns = brain.Assigned(n.Id) && brain.GetCurrentIntent(n.Id).Activity == "gathering";
                guest.Arrived = n.Position.Distance(guest.Mark) < .04;
                if (owns && n.Id < population && n.CourtesyPoint == null &&
                    (guest.Arrived || elapsed - group.Invited < 20)) continue;
                // An emergency can already have taken over this resident.
                if (owns) brain.ReleaseDuty(n.Id);
                members.RemoveAt(j);
            }
            var assembled = members.Count(m => m.Arrived) >= 3;
            if (members.Count >= 3 && (group.Incident == null || assembled) && group.Incident?.Resolved != true &&
                !(refreshOnly && ClockHour is >= 22 or < 6))
            {
                if (refreshOnly) continue;
                if (group.Incident == null && assembled)
                    group.Incident = brain.AnnounceGathering(group.Title, group.Center.X, group.Center.Z);
                if (group.Incident != null) { ContinueConversation(brain, group, group.Incident); continue; }
                if (elapsed - group.Invited < 20 && cognitiveEvents > 0 && ClockHour is >= 6 and < 22) continue;
            }
            if (group.Incident != null) brain.DisperseGathering(group.Incident);
            foreach (var member in members) brain.ReleaseDuty(member.Id);
            gatherings.RemoveAt(i);
        }
    }

    private void ContinueConversation(IntelligenceWorld brain, Gathering group, TownEvent incident)
    {
        var age = elapsed - incident.Started;
        var guests = group.Members;
        var turn = (int)(age / 4) % guests.Count;
        while (!guests[turn].Arrived) turn = (turn + 1) % guests.Count;
        var speaker = guests[turn];
        foreach (var member in guests)
        {
            if (!member.Arrived) continue;
            var n = neighbors[member.Id];
            var speaking = member == speaker;
            var target = speaking ? group.Center : speaker.Mark;
            var delta = target - n.Position;
            var yaw = Math.IEEERemainder(Math.Atan2(delta.X, delta.Z) - n.Yaw, Math.Tau);
            n.Yaw += Math.Clamp(yaw, -4 * FixedStep, 4 * FixedStep);
            var gesture = speaking ? "speaking" : "listening";
            var old = brain.GetCurrentIntent(n.Id);
            int? listenerTarget = speaking ? null : speaker.Id;
            if (old.Gesture == gesture && old.PartnerId == listenerTarget) continue;
            var story = speaking ? "Telling a story to the group." : $"Listening to {neighbors[speaker.Id].Name}.";
            brain.Assign(n.Id, new("gathering", story, member.Mark.X, member.Mark.Z,
                false, false, false, null, listenerTarget, null, gesture, incident.Expires, []));
        }
        if (age >= 20 && !group.Shared)
        {
            brain.ExchangeNews(incident, guests.Select(g => g.Id).ToArray());
            group.Shared = true;
        }
    }

    // Only people already on this pavement were invited. Keep the short
    // approach off the road and yield if a parking vehicle cuts across it.
    private void StepGathering(Neighbor n, AgentIntent intent, double dt)
    {
        n.State = intent.Gesture.Length == 0 ? "Joining the neighbors" : intent.Gesture;
        var delta = new Point(intent.DestinationX, intent.DestinationZ) - n.Position;
        if (delta.Length < .04) return;
        var next = n.Position + delta.Normalized * Math.Min(delta.Length, n.WalkingPace * dt);
        if (VehicleBlocksStep(n.Position, next)) return;
        n.Position = next;
        n.Walking = true;
        n.Yaw = Math.Atan2(delta.X, delta.Z);
    }
}
