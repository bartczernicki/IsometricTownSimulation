using IsometricTownSimulation.Activities;
using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Housing;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Layouts;
using IsometricTownSimulation.Residents;
using IsometricTownSimulation.Transportation.Roads;
using static IsometricTownSimulation.TownSimulation;

namespace IsometricTownSimulation.Events.Random;

/// <summary>
/// Invites nearby residents to meet on the sidewalk and announces a gathering
/// once three guests arrive. Guests take turns speaking and exchange news
/// until the gathering expires or too few guests remain.
/// </summary>
internal sealed class Gatherings(TownSimulation town)
{
    private readonly List<(string Title, Point Origin, bool Station)> invitations = [];
    private readonly List<Gathering> groups = [];

    internal IReadOnlyList<Gathering> Active => groups;

    internal Gathering? FindByIncident(string id) => groups.Find(g => g.Incident?.Id == id);

    internal void Invite(string title, double x, double z, bool station) =>
        invitations.Add((title, new(x, z), station));

    internal void Reset()
    {
        groups.Clear();
        invitations.Clear();
    }

    // Tuck the conversation into the inside of a block. Keep both axes of
    // the sidewalk grid and the last leg of each entrance free for walkers.
    private static double Inset(double p, double[] roads)
    {
        foreach (var road in roads)
            if (Math.Abs(p - road) < 7.1) return road + Math.CopySign(7.1, p - road);
        return p;
    }

    private bool ChatSpot(Point center, Point mark) =>
        SceneGeometry.StandingRoom(mark) && town.SceneGeometry.ClearScenePath(center, mark) &&
        !TownLayout.ParkPlantings.Any(t => mark.Distance(new(t.X, t.Z)) < 1) &&
        !TownLayout.StreetHydrants.Any(t => mark.Distance(new(t.X, t.Z)) < 1) &&
        !TownLayout.ParkedScenery.Any(c => mark.Distance(new(c.X, c.Z)) < 3) &&
        !town.SceneGeometry.NearEntrance(mark);

    private void InviteNeighbors(IntelligenceWorld brain, string title, Point origin, bool station)
    {
        var available = town.ActiveResidents.Where(n =>
            n.Role == "walker" && brain.Residents[n.Id].Appearance?.Category != "child" &&
            n.VisitStage == "" && !n.Crossing && n.WaitingCrossing < 0 && n.State != "Waiting to cross" &&
            !n.VehicleId.HasValue && !n.CourtesyPoint.HasValue && !n.ReturningToCurb &&
            !town.Schedule.HasDuty(n.Id) && !town.Scheduled.IsDining(n.Id) && brain.CanAttend(n.Id) &&
            !brain.GetCurrentIntent(n.Id).WantsVehicle && !town.Courtesy.OnRoad(n.Position)).ToArray();
        if (available.Length < 3) return;

        // The platform has a low roof and a narrow deck. Meet beside its
        // center, away from the benches and the path to the train.
        var (roadX, roadZ) = town.Layout;
        IEnumerable<Point> centers = station ? [new(-35, -47.89), new(-31, -47.89)] :
            available.Select(n => new Point(Inset(n.Position.X, roadX), Inset(n.Position.Z, roadZ)))
                .Prepend(new(Inset(origin.X, roadX), Inset(origin.Z, roadZ)))
                .Where(p => Math.Abs(p.X) < roadX[^1] && p.Z > roadZ[0] && p.Z < roadZ[^1] &&
                    !(p.X > 24 && p.Z is > 24 and < 38))
                .Distinct().OrderBy(p => p.Distance(origin));
        foreach (var center in centers)
        {
            if (groups.Any(g => center.Distance(g.Center) < 6) ||
                brain.Events.Any(e => e is { Kind: "fight", Resolved: false } && center.Distance(new(e.X, e.Z)) < 6))
                continue;
            var locals = available.Where(n => n.Position.Distance(center) < 10 && !town.WalkDetours.CrossesRoad(n.Position, center))
                .OrderBy(n => n.Position.Distance(center)).Take(8).ToArray();
            if (locals.Length < 3) continue;

            var group = new Gathering(title, center, town.Elapsed);
            Point[] offsets = station ? [new(-.92, -.49), new(.8, -.49), new(.93, .49), new(-.79, .49)] :
                [new(-.81, -.65), new(.68, -.83), new(.81, .72), new(-.67, .84)];
            var marks = offsets.Select(o => center + o).Where(m => ChatSpot(center, m)).ToList();
            if (marks.Count < 3) continue;
            foreach (var n in locals)
            {
                var mark = marks.MinBy(m => n.Position.Distance(m));
                if (!town.SceneGeometry.ClearScenePath(n.Position, mark) || WalkDetours.CutsThroughLot(n.Position, mark)) continue;
                group.Members.Add(new(n.Id, mark));
                marks.Remove(mark);
                if (marks.Count == 0) break;
            }
            if (group.Members.Count < 3) continue;
            groups.Add(group);
            foreach (var guest in group.Members)
            {
                Homes.ResetJourney(town.Resident(guest.Id));
                brain.Assign(guest.Id, new("gathering", "Walking over to join the neighbors.", guest.Mark.X,
                    guest.Mark.Z, true, false, false, null, null, null, "", town.Elapsed + 20, []),
                    group, DecisionType.AssignedActivity, group.Invitation);
            }
            return;
        }
    }

    internal void Update(bool refreshOnly = false)
    {
        var brain = town.Brain;
        if (!refreshOnly)
        {
            foreach (var request in invitations)
                InviteNeighbors(brain, request.Title, request.Origin, request.Station);
            invitations.Clear();
        }
        for (var i = groups.Count - 1; i >= 0; i--)
        {
            var group = groups[i];
            var members = group.Members;
            for (var j = members.Count - 1; j >= 0; j--)
            {
                var guest = members[j];
                var n = town.Resident(guest.Id);
                var owns = brain.Assigned(n.Id) && brain.GetCurrentIntent(n.Id).Activity == "gathering";
                guest.Arrived = n.Position.Distance(guest.Mark) < .04;
                if (owns && n.Id < town.Population && n.CourtesyPoint == null &&
                    (guest.Arrived || town.Elapsed - group.Invited < 20)) continue;
                // An emergency can already have taken over this resident.
                if (owns)
                {
                    var timedOut = n.Id < town.Population && n.CourtesyPoint == null;
                    brain.ReleaseDuty(n.Id, group, timedOut ? DecisionOutcome.Abandoned : DecisionOutcome.Interrupted,
                        timedOut ? "The invitation expired before arrival." : "The resident had to leave the group.");
                }
                members.RemoveAt(j);
            }
            var assembled = members.Count(m => m.Arrived) >= 3;
            if (members.Count >= 3 && (group.Incident == null || assembled) && group.Incident?.Resolved != true &&
                !(refreshOnly && town.ClockHour is >= 22 or < 6))
            {
                if (refreshOnly) continue;
                if (group.Incident == null && assembled)
                    group.Incident = brain.AnnounceGathering(group.Title, group.Center.X, group.Center.Z);
                if (group.Incident != null) { ContinueConversation(brain, group, group.Incident); continue; }
                if (town.Elapsed - group.Invited < 20 && town.EventFrequency > 0 && town.ClockHour is >= 6 and < 22) continue;
            }
            if (group.Incident != null) brain.DisperseGathering(group.Incident);
            foreach (var member in members)
            {
                var joined = group.Incident != null && member.Arrived;
                brain.ReleaseDuty(member.Id, group, joined ? DecisionOutcome.Completed : DecisionOutcome.Abandoned,
                    joined ? "The neighbors finished talking." : "The group dispersed before the resident could join in.");
            }
            groups.RemoveAt(i);
        }
    }

    private void ContinueConversation(IntelligenceWorld brain, Gathering group, TownEvent incident)
    {
        var age = town.Elapsed - incident.Started;
        var guests = group.Members;
        var turn = (int)(age / 4) % guests.Count;
        while (!guests[turn].Arrived) turn = (turn + 1) % guests.Count;
        var speaker = guests[turn];
        foreach (var member in guests)
        {
            if (!member.Arrived) continue;
            var n = town.Resident(member.Id);
            var speaking = member == speaker;
            var target = speaking ? group.Center : speaker.Mark;
            var delta = target - n.Position;
            var yaw = Math.IEEERemainder(Math.Atan2(delta.X, delta.Z) - n.Yaw, Math.Tau);
            n.Yaw += Math.Clamp(yaw, -4 * FixedStep, 4 * FixedStep);
            var gesture = speaking ? "speaking" : "listening";
            var old = brain.GetCurrentIntent(n.Id);
            int? listenerTarget = speaking ? null : speaker.Id;
            if (old.Gesture == gesture && old.PartnerId == listenerTarget) continue;
            var story = speaking ? "Telling a story to the group." : $"Listening to {town.Resident(speaker.Id).Name}.";
            brain.Assign(n.Id, new("gathering", story, member.Mark.X, member.Mark.Z,
                false, false, false, null, listenerTarget, null, gesture, incident.Expires, []),
                group, DecisionType.AssignedActivity, group.Invitation);
        }
        if (age >= 20 && !group.Shared)
        {
            brain.ExchangeNews(incident, guests.Select(g => g.Id).ToArray());
            group.Shared = true;
        }
    }

    internal ActivityPose? ConversationPose(Resident n) =>
        n is { Activity: "gathering", Walking: false } &&
        town.Brain.GetCurrentIntent(n.Id) is { Activity: "gathering", Gesture: "speaking" or "listening" } chat
            ? new($"gathering/{n.Id}", chat.Gesture, n.Position.X, n.Position.Z, n.Yaw, 0)
            : null;

    // Only people already on this pavement were invited. Keep the short
    // approach off the road and yield if a parking vehicle cuts across it.
    internal void Step(Resident n, AgentIntent intent, double dt)
    {
        n.State = intent.Gesture.Length == 0 ? "Joining the neighbors" : intent.Gesture;
        var delta = new Point(intent.DestinationX, intent.DestinationZ) - n.Position;
        if (delta.Length < .04) return;
        var next = n.Position + delta.Normalized * Math.Min(delta.Length, n.WalkingPace * dt);
        if (town.Society.VehicleBlocksStep(n.Position, next)) return;
        n.Position = next;
        n.Walking = true;
        n.Yaw = Math.Atan2(delta.X, delta.Z);
    }
}
