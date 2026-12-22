using System.Text.Json;
using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Housing;
using IsometricTownSimulation.Intelligence;

namespace IsometricTownSimulation;

public sealed partial class TownSimulation
{
    internal void CheckGatherings()
    {
        static void Check(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException(reason);
        }
        var chance = IntelligenceWorld.RandomEventChance(FixedStep, 1);
        Check(Math.Abs(Math.Pow(1 - chance, 30 / FixedStep) - Math.Exp(-1)) < 1e-10 &&
            IntelligenceWorld.RandomEventChance(30, 0) == 0 &&
            Math.Abs(IntelligenceWorld.RandomEventChance(10, 3) - IntelligenceWorld.RandomEventChance(30, 1)) < 1e-10,
            "Random triggers should average one every 30 town minutes at 1× and scale with the slider");

        Configure("traffic", 0);
        Configure("people", 70);
        Configure("time", 11);
        Configure("eventFrequency", 0);
        Configure("sociability", 0);
        Advance(0);
        var brain = Intelligence!;
        var center = new Point(-3.2, 5.2);
        var guests = neighbors.Take(population).Where(n => n.Role == "walker" && brain.CanAttend(n.Id) &&
            !Schedule.Duties.ContainsKey(n.Id) && brain.Residents[n.Id].Appearance?.Category != "child").Take(4).ToArray();
        Check(guests.Length == 4, "Expected four available residents");
        Point[] starts = [new(-1.6, -2), new(2, -1.2), new(2, 2), new(-1.1, 3)];
        for (var i = 0; i < guests.Length; i++)
        {
            var n = guests[i];
            Homes.ResetJourney(n);
            n.VisitStage = "";
            n.Position = center + starts[i];
            n.Node = WalkDetours.NearestWalkNode(n.Position);
        }
        Society.RebuildSpatialIndex();
        Configure("eventFrequency", 1);
        brain.InviteGathering!.Invoke("Neighbors stop to catch up", center.X, center.Z, false);
        Events.Gatherings.Update(refreshOnly: true);
        Check(Events.Gatherings.Active.Count == 0, "A schedule refresh processed a pending invitation");
        Events.Gatherings.Update();
        var group = Events.Gatherings.Active.Single();
        Check(group.Members.Count == 4 && group.Incident == null && Moments.Capture().All(m => m.Kind != "gathering"),
            "Announced a gathering before anyone arrived");
        var first = Advance(.1);
        Check(group.Members.Any(m => first.Neighbors[m.Id].Walking), "Nobody walked to the circle");
        while (group.Incident == null && elapsed < 25) Advance(.05);
        var e = group.Incident ?? throw new Exception("Missing group after assembly");
        Check(group.Members.Count(m => m.Arrived) >= 3 && Math.Abs(e.Expires - e.Started - 60) < 1e-8,
            "Clock started before the third arrival or incorrect duration");
        Check(PauseForMoment(e.Id) is { } focus && focus.X == e.X && focus.Z == e.Z &&
            group.Members.Where(m => m.Arrived).All(m => focus.Detail.Contains(neighbors[m.Id].Name)),
            "Gathering visit must show the actual circle and people present");
        var frozen = elapsed;
        Check(Advance(.25).Elapsed == frozen, "Gathering changed while paused");
        Configure("paused", false);
        Configure("eventFrequency", 0);
        Configure("speed", 4);
        var speakers = new HashSet<int>();
        while (elapsed < e.Started + 40)
        {
            var frame = Advance(.15);
            var people = group.Members.Where(m => m.Arrived).Select(m => frame.Neighbors[m.Id]).ToArray();
            Check(people.Length is 3 or 4 && people.All(n => !n.Walking && n.Activity == "gathering" &&
                !Courtesy.OnRoad(new(n.X, n.Z)) && n.Interaction?.Kind is "speaking" or "listening"), "Missing conversation");
            speakers.Add(people.Single(n => n.Interaction!.Kind == "speaking").Id);
            Check(people.All(n => people.All(p => p.Id == n.Id ||
                new Point(p.X, p.Z).Distance(new(n.X, n.Z)) > 1)), "Neighbors overlap");
            Check(frame.Moments!.Count(m => m.Id == e.Id) == 1, "Lost the live group");
        }
        Check(speakers.Count == 4, "Each participant should have a speaking turn");
        var saved = ExportMemory();
        using var data = JsonDocument.Parse(saved);
        foreach (var member in group.Members)
        {
            var memory = data.RootElement.GetProperty("residents")[member.Id];
            Check(memory.GetProperty("memories").EnumerateArray().Count(m =>
                m.GetProperty("kind").GetString() == "social" && m.GetProperty("eventId").GetString() == e.Id) == 1 &&
                memory.GetProperty("relationships").EnumerateArray().Count(r => speakers.Contains(r.GetProperty("otherId").GetInt32())) == 3,
                "Conversation must create one memory and three connections");
        }
        var restored = CreateGame(1946);
        restored.ImportMemory(saved);
        Check(restored.GetIncidents().Single(i => i.Id == e.Id).Resolved && restored.PauseForMoment(e.Id) == null,
            "A reload should not offer a visit to a vanished group");
        while (elapsed < e.Expires + .1) Advance(.05);
        Check(e.Resolved && PauseForMoment(e.Id) == null && speakers.All(id => brain.GetCurrentIntent(id).Activity != "gathering"),
            "The group did not disperse after one town hour");
        Configure("people", 2);
        Configure("eventFrequency", 3);
        for (int i = 0; i < 120; i++) Advance(.25);
        Check(Events.Gatherings.Active.Count == 0 && !Moments.Capture().Any(m => m.Kind == "gathering"), "Announced an unstaffed gathering");
        Console.WriteLine("PASS · 30-minute triggers, physical assembly, alternating speakers, memories, focus, reload and dispersal");
    }
}
