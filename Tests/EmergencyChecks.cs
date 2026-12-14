namespace Americana.Simulation;

public sealed partial class TownSimulation
{
    internal void CheckIncidentDay(int frequency, int days)
    {
        Configure("eventFrequency", frequency);
        Configure("speed", 4);
        var incidents = new HashSet<string>();
        int classes = 0, conflicts = 0;
        var departures = new HashSet<int>();
        for (var i = 0; i < days * 1440; i++)
        {
            var f = Advance(.25);
            foreach (var item in localIncidents.Values)
                if (incidents.Add(item.Id)) Console.WriteLine($"{frequency}× {hour:F2} {item.Title}");
            if (i % 10 == 0) SocietyChecks.VerifyFootprints(f);
            if (hour is >= 2 and < 3)
                foreach (var d in duties.Values)
                    if (d.WalkHome is not null) departures.Add(d.Actor);
            if (i % 1440 == (24 - StartHour + 3) * 60 + 10)
            {
                Console.WriteLine($"Closing crowd · {departures.Count} unsteady walkers, {curbMarks.Count} pavement marks");
                departures.Clear();
            }
            if (lateCar != null) conflicts++;
            classes = Math.Max(classes, f.Neighbors.Count(n => n.Activity == "studio" && n.Interaction?.Kind == "swingdance"));
            if (fire is { } scene && elapsed - scene.Started > 450)
                throw new Exception("Fire dispatch stalled " + string.Join(", ", engines.Select(c =>
                    $"{c.Status} {c.Position.X:F2},{c.Position.Z:F2}, {c.Distance:F2}/{c.Route.Length:F2} at {c.Velocity:F2} blocked by {c.BlockedBy} " +
                    string.Join(" / ", NearbyCars(c.Position, 10).Where(other => other != c).Select(other =>
                        $"#{other.Id} {other.Position.X:F1},{other.Position.Z:F1} {other.Status} blocked by {other.BlockedBy}")))));
        }
        var fires = incidents.Count(id => id.StartsWith("event-fire-"));
        var accidents = incidents.Count - fires;
        Console.WriteLine($"{days} day(s), {fires} fires, {accidents} collisions, {conflicts} late braking samples, {classes} dancers");
        if (classes < 2 || frequency > 0 && (fires == 0 || accidents == 0) ||
            frequency == 0 && incidents.Count > 0) throw new Exception("Missing or unexpected events");
    }

    internal void CheckFire(int building)
    {
        Configure("traffic", 0);
        Configure("eventFrequency", 0);
        Configure("time", 1);
        Configure("dayCycle", false);
        Advance(0);
        if (!TryStartFire(building)) throw new Exception($"No tenants in {building}");
        var scene = fire!;
        bool help = false, stairs = false, rescued = false, assembled = false;
        for (int i = 0; i < 6400 && fire != null; i++)
        {
            elapsed += FixedStep;
            RebuildSpatialIndex();
            StepFire();
            foreach (var (id, person) in scene.Evacuees)
            {
                MoveEvacuee(neighbors[id]);
                help |= person.Pose == "help";
                stairs |= person.Pose == "stairs";
                rescued |= person.Call >= 0 && person.Outside;
            }
            assembled |= scene.Evacuees.Count > 0 && scene.Evacuees.Values.All(e => e.Pose == "watchfire");
            if (VehicleFootprintsOverlap(engines[0].Position, engines[0].Yaw, engines[1].Position, engines[1].Yaw, "fire", "fire"))
                throw new Exception("Engines collided");
        }
        if (fire != null || !help || !rescued || !assembled || stairs != (building >= 5) ||
            Math.Abs(scene.ClearAt - scene.WaterAt - 120) > FixedStep)
            throw new Exception($"Fire {building} failed at {elapsed} " + string.Join(" / ", engines.Select(c =>
                $"{c.Status} {c.Position.X:F2},{c.Position.Z:F2} blocked by {c.BlockedBy} at {c.Distance:F2}/{c.Route.Length:F2}")));
        Console.WriteLine($"PASS · court {building}, ladder rescue, water {scene.ClearAt - scene.WaterAt:F1}s, both engines back at {elapsed:F1}");
    }

    internal void CheckImpact()
    {
        var c = cars[4];
        var n = neighbors.First(n => n.Id > 50 && intelligence!.Residents[n.Id].Appearance!.Category != "child");
        c.Velocity = 3.4;
        n.Position = new(0, 0);
        StartImpact(c, n);
        for (int i = 0; i < 660; i++)
        {
            elapsed += FixedStep;
            if (impact == null) break;
            MoveImpact(impact);
            if (i == 45 && (GetActivity(n.Id)?.Kind != "knockout" || n.Position.Length < .7 || c.Velocity > 0))
                throw new Exception("Missing impact motion or daze");
        }
        if (impact != null) throw new Exception("Pedestrian did not recover");
        Console.WriteLine("PASS · impact, stopped car, daze and recovery");
    }

    internal void CheckClosingCrowd()
    {
        Configure("time", 1);
        Configure("speed", 4);
        Configure("eventFrequency", 0);
        var walkers = new HashSet<int>();
        for (int tick = 0; tick < 119; tick++)
        {
            Advance(.25);
            foreach (var d in duties.Values)
                if (d.WalkHome != null) walkers.Add(d.Actor);
        }
        Console.WriteLine($"Closing · {walkers.Count} staggered, {curbMarks.Count} marks");
        if (walkers.Count is < 7 or > 8 || curbMarks.Count is < 2 or > 3) throw new Exception("Missing closing crowd");
    }
}
