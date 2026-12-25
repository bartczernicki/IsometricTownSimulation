using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Events.Random;
using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Layouts;
using IsometricTownSimulation.Residents;
using IsometricTownSimulation.Transportation.Parking;
using IsometricTownSimulation.Transportation.Roads;

namespace IsometricTownSimulation;

public sealed partial class TownSimulation
{
    internal void CheckEvacuationSpots()
    {
        // Seed 6012 left a sedan 43 cm from bay 61, yielding indefinitely to a
        // stationary evacuee. Check the full parking curves even in a vacant town.
        var spots = new List<Point>();
        foreach (var id in TownLayout.CourtNames.Keys)
        {
            var site = Layout.Sites.Single(s => s.Id == id);
            var scene = new ApartmentFire(site, int.Parse(id.AsSpan(5)), 0, 0);
            var capacity = Brain.Residents.Count(r => r.HomePlaceId == id);
            for (var i = 0; i < capacity; i++)
            {
                var spot = scene.AssemblyPoint(i);
                if (!SceneGeometry.WalkingPositionClear(spot) || spots.Any(p => p.Distance(spot) < .4) ||
                    WalkDetours.CrossesRoad(spot, spot) ||
                    TownLayout.Obstacles.Any(w => spot.X > w.MinX && spot.X < w.MaxX && spot.Z > w.MinZ && spot.Z < w.MaxZ))
                    throw new Exception($"No clear pavement for evacuee {i} at {id} ({spot.X:F2},{spot.Z:F2}).");

                // A clear waiting spot is only useful if the tenant can reach it from the door.
                var from = scene.Door;
                for (var turn = 0; turn < 3 && from != spot; turn++)
                {
                    var next = scene.AssemblyWaypoint(from, spot);
                    if (!SceneGeometry.WalkingPathClear(from, next) || WalkDetours.CrossesRoad(from, next))
                        throw new Exception($"Blocked evacuation route at {id} from {from.X:F2},{from.Z:F2} to {next.X:F2},{next.Z:F2}.");
                    from = next;
                }
                if (from != spot) throw new Exception($"Unreachable assembly point {i} at {id}.");
                spots.Add(spot);
            }
        }
        if (spots.Count != 288) throw new Exception("Expected 48 evacuation spots at each of six courts.");

        bool reproduced = false;
        foreach (var bay in Parking.Bays)
        {
            var route = new Route();
            route.Add(bay.Approach);
            ParkingManager.AddParkingCurve(route, bay.Approach, bay.Position, bay.Direction, true, bay.IsBicycle);
            ParkingManager.AddParkingCurve(route, bay.Position, bay.Exit, bay.Direction, false, bay.IsBicycle);
            string[] kinds = bay.IsBicycle ? ["bicycle"] : ["sedan", "delivery"];
            foreach (var kind in kinds)
            foreach (var run in route.SweptRuns(0, route.Length))
            {
                // Move the pedestrian in the opposite direction in the car's
                // frame, testing every point of the run with the driving margin.
                var hull = Society.VehicleHull(run.A, run.Yaw, kind);
                Point Local(Point d) => new(d.X * hull.Forward.X + d.Z * hull.Forward.Z,
                    d.X * hull.Side.X + d.Z * hull.Side.Z);
                bool Blocks(Point p) => WalkDetours.SegmentRectangle(Local(p - hull.Center),
                    Local(p - hull.Center - (run.B - run.A)), hull.Length + .15, hull.Width + .15);
                if (kind == "sedan" && Blocks(new(26.65, 50.81))) reproduced = true;
                foreach (var p in spots)
                    if (Math.Abs(p.X - run.A.X) < 4 && Math.Abs(p.Z - run.A.Z) < 4 && Blocks(p))
                        throw new Exception($"Evacuee at {p.X:F2},{p.Z:F2} blocks {kind} at bay {bay.Id}.");
            }
        }
        if (!reproduced) throw new Exception("The original parking conflict was not exercised.");
        Console.WriteLine("PASS · all court evacuation spots clear parking arrivals and departures");
    }

    internal static void CheckIndependentFires()
    {
        var first = CreateGame(1946);
        var second = CreateGame(1946);
        first.Advance(0);
        second.Advance(0);
        if (new TownSimulation().StartApartmentFire("home-3"))
            throw new Exception("A town without resident intelligence accepted a fire.");
        if (!first.StartApartmentFire("home-3") || second.Advance(0).Fire != null ||
            second.GetIncidents().Any(e => e.Kind == "fire"))
            throw new Exception("An alarm leaked into another town with the same seed.");
        if (!second.StartApartmentFire("home-4") || first.Advance(0).Fire?.Site != "home-3")
            throw new Exception("Two towns could not dispatch their own fire crews.");

        first.Configure("time", 12);
        if (first.Advance(0).Fire != null || first.GetIncidents().Any(e => e.Kind == "fire") ||
            second.Advance(0).Fire?.Site != "home-4")
            throw new Exception("A clock change must reset only the selected town's fire.");
        Console.WriteLine("PASS · independent fire crews, bulletins and clock resets");
    }

    internal void CheckIncidentDay(int frequency, int days)
    {
        Configure("eventFrequency", frequency);
        Configure("speed", 4);
        var seen = new HashSet<string>();
        int classes = 0, conflicts = 0;
        var departures = new HashSet<int>();
        for (var i = 0; i < days * 1440; i++)
        {
            var f = Advance(.25);
            foreach (var item in Events.Incidents.Bulletin)
                if (seen.Add(item.Id)) Console.WriteLine($"{frequency}× {hour:F2} {item.Title}");
            if (i % 10 == 0) SocietyChecks.VerifyFootprints(f);
            if (hour is >= 2 and < 3)
                foreach (var d in Schedule.Duties.Values)
                    if (d.WalkHome is not null) departures.Add(d.Actor);
            if (i % 1440 == (24 - StartHour + 3) * 60 + 10)
            {
                Console.WriteLine($"Closing crowd · {departures.Count} unsteady walkers, {NightWalks.MarkCount} pavement marks");
                departures.Clear();
            }
            if (Events.Incidents.HasLateDriver) conflicts++;
            classes = Math.Max(classes, f.Neighbors.Count(n => n.Activity == "studio" && n.Interaction?.Kind == "swingdance"));
            if (Events.Incidents.Fire.Current is { } scene && elapsed - scene.Started > 450)
                throw new Exception("Fire dispatch stalled " + string.Join(", ", Events.Incidents.Fire.Engines.Select(c =>
                    $"{c.Status} {c.Position.X:F2},{c.Position.Z:F2}, {c.Distance:F2}/{c.Route.Length:F2} at {c.Velocity:F2} blocked by {c.BlockedBy} " +
                    string.Join(" / ", Society.NearbyCars(c.Position, 10).Where(other => other != c).Select(other =>
                        $"#{other.Id} {other.Position.X:F1},{other.Position.Z:F1} {other.Status} blocked by {other.BlockedBy}")))));
        }
        var fires = seen.Count(id => id.StartsWith("event-fire-"));
        var accidents = seen.Count - fires;
        Console.WriteLine($"{days} day(s), {fires} fires, {accidents} collisions, {conflicts} late braking samples, {classes} dancers");
        if (classes < 2 || frequency > 0 && (fires == 0 || accidents == 0) ||
            frequency == 0 && seen.Count > 0) throw new Exception("Missing or unexpected events");
    }

    internal void CheckManualCalls()
    {
        Configure("eventFrequency", 0);
        Configure("speed", 4);
        Advance(0);
        foreach (var id in TownLayout.CourtNames.Keys)
        {
            if (!StartApartmentFire(id) || Events.Incidents.Fire.Current is not { } scene) throw new Exception($"Dispatch failed at {id}");
            for (int i = 0; i < 450 && Events.Incidents.Fire.Current != null; i++)
            {
                var frame = Advance(.25);
                if (i % 10 == 0) SocietyChecks.VerifyFootprints(frame);
                if (frame.Fire is { } active && (active.Site != id || active.Engines.Length != 2))
                    throw new Exception("Wrong dispatch");
            }
            if (Events.Incidents.Fire.Current != null || scene.WaterAt < 0 || Math.Abs(scene.ClearAt - scene.WaterAt - 120) > FixedStep)
                throw new Exception($"Dispatch stalled at {id} " + string.Join(" / ", Events.Incidents.Fire.Engines.Select(c =>
                    $"{c.Status} {c.Position.X:F2},{c.Position.Z:F2} blocked by {c.BlockedBy}")));
            Console.WriteLine($"PASS · {id}, both engines returned in {elapsed - scene.Started:F0} minutes with traffic");
        }
    }

    internal void CheckFire(int building, bool empty = false)
    {
        Configure("traffic", 0);
        Configure("eventFrequency", 0);
        if (empty) Configure("people", 0);
        Configure("time", 1);
        Configure("dayCycle", false);
        Configure("paused", true);
        Advance(0);
        if (StartApartmentFire("home-0") || StartApartmentFire("firehouse") || empty && Events.Incidents.Fire.TryStart())
            throw new Exception("Invalid target or spontaneous vacant fire");
        var site = $"home-{building}";
        if (!StartApartmentFire(site) || StartApartmentFire("home-4")) throw new Exception("Manual dispatch failed or overlapped");
        var pausedScene = Advance(.25);
        if (pausedScene.Fire?.Site != site || !pausedScene.Paused || pausedScene.Fire.Age != 0 ||
            (pausedScene.Fire.Balcony < 0) != empty || pausedScene.Moments!.Count(m => m.Kind == "fire") != 1)
            throw new Exception("Wrong pause state, target, rescue or event");
        Configure("paused", false);
        var scene = Events.Incidents.Fire.Current!;
        var evacuations = new Dictionary<int, long>();
        foreach (var id in scene.Evacuees.Keys)
        {
            if (Brain.GetDecisionHistory(id) is not
                [{ DecisionType: DecisionType.EmergencyOverride, Trigger.EventId: not null } evacuation,
                 { Outcome: DecisionOutcome.Interrupted } prior, ..] || evacuation.InterruptedDecisionId != prior.DecisionId)
                throw new Exception($"Resident {id} lost the link from their home routine to evacuation.");
            evacuations.Add(id, evacuation.DecisionId);
        }
        var engines = Events.Incidents.Fire.Engines;
        bool help = false, stairs = false, rescued = false, assembled = false;
        for (int i = 0; i < 6400 && Events.Incidents.Fire.Current != null; i++)
        {
            elapsed += FixedStep;
            Society.RebuildSpatialIndex();
            Events.Incidents.Fire.Step();
            if (Events.Incidents.Fire.Current is { ClearAt: >= 0 } && StartApartmentFire(site))
                throw new Exception("Accepted call before crews returned");
            foreach (var (id, person) in scene.Evacuees)
            {
                Events.Incidents.Fire.MoveEvacuee(neighbors[id]);
                help |= person.Pose == "help";
                stairs |= person.Pose == "stairs";
                rescued |= person.Call >= 0 && person.Outside;
            }
            assembled |= scene.Evacuees.Count > 0 && scene.Evacuees.Values.All(e => e.Pose == "watchfire");
            if (Society.VehicleFootprintsOverlap(engines[0].Position, engines[0].Yaw, engines[1].Position, engines[1].Yaw, "fire", "fire"))
                throw new Exception("Engines collided");
        }
        if (Events.Incidents.Fire.Current != null || help == empty || rescued == empty || assembled == empty || stairs != (!empty && building >= 5) ||
            scene.WaterAt < 0 ||
            Math.Abs(scene.ClearAt - scene.WaterAt - 120) > FixedStep)
            throw new Exception($"Fire {building} failed at {elapsed} " + string.Join(" / ", Events.Incidents.Fire.Engines.Select(c =>
                $"{c.Status} {c.Position.X:F2},{c.Position.Z:F2} blocked by {c.BlockedBy} at {c.Distance:F2}/{c.Route.Length:F2}")));
        foreach (var (id, decisionId) in evacuations)
            if (!Brain.GetDecisionHistory(id).Any(d => d.DecisionId == decisionId && d.Outcome == DecisionOutcome.Completed))
                throw new Exception($"The all-clear did not complete resident {id}'s evacuation.");
        Console.WriteLine($"PASS · court {building}, {(empty ? "vacant" : "ladder rescue")}, water {scene.ClearAt - scene.WaterAt:F1}s, both engines back at {elapsed:F1}");
    }

    internal void CheckImpact()
    {
        var c = cars[4];
        var n = neighbors.First(n => n.Id > 50 && Intelligence!.Residents[n.Id].Appearance!.Category != "child");
        c.Velocity = 3.4;
        // A sideways impact must leave the opposite curb reachable past the signal.
        c.Yaw = Math.PI / 2;
        var start = new Point(14.9, 20);
        var curb = walks.First(w => w.Position == new Point(14.9, 25.1));
        n.Position = start;
        n.Crossing = true;
        n.Path = new([curb.Id]);
        Events.Incidents.StartImpact(c, n);
        for (int i = 0; i < 660; i++)
        {
            elapsed += FixedStep;
            if (Events.Incidents.Collision is not { } hit) break;
            Events.Incidents.MoveImpact(hit);
            if (i == 45 && (GetActivity(n.Id)?.Kind != "knockout" || n.Position.Distance(start) < .7 || c.Velocity > 0))
                throw new Exception("Missing impact motion or daze");
        }
        if (Events.Incidents.Collision != null) throw new Exception("Pedestrian did not recover");
        if (!SceneGeometry.WalkingPathClear(n.Position, curb.Position))
            throw new Exception("Pedestrian stranded behind a signal after recovery");
        Console.WriteLine("PASS · impact, stopped car, daze and recovery");
    }

    internal void CheckClosingCrowd()
    {
        Configure("time", 1);
        Configure("speed", 4);
        Configure("eventFrequency", 0);
        Configure("dayCycle", true);
        var frame = Advance(0);
        while (frame.Time < 2) frame = Advance(.25);
        var crowd = VenueVisits.LastCall.Guests.ToHashSet();
        var (unsteady, severe) = CheckClosingSelection(crowd);
        var walkers = new HashSet<int>();
        var sick = new HashSet<int>();
        for (int tick = 0; tick < 88; tick++)
        {
            Advance(.25);
            foreach (var d in Schedule.Duties.Values)
                if (d.WalkHome != null && crowd.Contains(d.Actor))
                {
                    walkers.Add(d.Actor);
                    if (d.Pose == "sick") sick.Add(d.Actor);
                }
        }
        Console.WriteLine($"Closing · {walkers.Count}/{unsteady.Count} staggered, {sick.Count}/{severe.Count} sick, {NightWalks.MarkCount} marks");
        if (unsteady.Count == 0 || !walkers.SetEquals(unsteady) || !sick.SetEquals(severe) || NightWalks.MarkCount != severe.Count)
            throw new Exception("Closing crowd did not walk out and leave one curb mark per severe patron.");
    }
}
