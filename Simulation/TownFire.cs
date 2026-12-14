namespace Americana.Simulation;

public sealed partial class TownSimulation
{
    public sealed record EnginePose(double X, double Z, double Yaw, double Velocity, string Duty, double Door);
    public sealed record FirePose(string Site, int Unit, double Age, double Water, int Balcony, double Rescue, EnginePose[] Engines);
    private const int FirstEngine = FirstVisitor + ThroughSlots + 3;
    private const double WaterDuration = 2 / TownHoursPerSecond;
    private static readonly Point[] EngineBays = [new(-62.125, 56.6), new(-68, 56.6)];
    private readonly Car[] engines = EngineBays.Select((bay, i) => new Car
    {
        Id = FirstEngine + i, Kind = "fire", Position = bay, Parking = true, Cruise = 5.1, Status = "Ready"
    }).ToArray();

    private sealed class ApartmentFire(DistrictSite site, int building, int unit, double started)
    {
        public readonly DistrictSite Site = site;
        public readonly int Building = building, Unit = unit;
        public readonly double Started = started;
        public readonly Dictionary<int, Evacuee> Evacuees = [];
        public double WaterAt = -1, LadderAt = -1, ClearAt = -1;
        public int Calls;
        public Point Door => new(Site.X, Site.Z);
    }

    private sealed class Evacuee(double start, int floor, int call, Point spot)
    {
        public readonly double Start = start;
        public readonly int Floor = floor, Call = call;
        public readonly Point Spot = spot;
        public string Pose = "evacuate";
        public double Height = .43;
        public bool Outside;
    }

    private ApartmentFire? fire;

    private bool AtAffectedHome(Neighbor n, int building) =>
        n.Id < population && homes[n.Id].Building == building && n.Node == homes[n.Id].Door &&
        n.VehicleId == null && n.VisitStage is "inside" or "entering" && !IsPoliceDuty(n.Id);

    public bool StartApartmentFire(string buildingId) =>
        intelligence != null && buildingId != null && TownLayout.CourtNames.ContainsKey(buildingId) &&
        int.TryParse(buildingId.AsSpan("home-".Length), out var building) && TryStartFire(building);

    private bool TryStartFire(int building = -1)
    {
        if (fire != null) return false;
        var occupied = neighbors.Take(population).Where(n => homes[n.Id].Building >= 3 &&
            (building < 0 || homes[n.Id].Building == building) && AtAffectedHome(n, homes[n.Id].Building)).ToArray();
        // Random alarms need an occupant. A player can also pick a vacant
        // court, in which case the alarm starts at a street-facing window.
        if (occupied.Length == 0 && building < 0) return false;
        var tenant = occupied.Length == 0 ? null : occupied[(int)(incidentRandom.Next() * occupied.Length)];
        if (tenant != null) building = homes[tenant.Id].Building;
        var site = Layout.Sites.Single(s => s.Id == $"home-{building}");
        var resident = tenant == null ? null : intelligence!.Residents[tenant.Id];
        fire = new(site, building, resident?.HomeUnit ?? 0, elapsed);
        var residents = occupied.Where(n => homes[n.Id].Building == building).OrderBy(_ => incidentRandom.Next()).ToArray();
        fire.Calls = Math.Min(residents.Length, incidentRandom.Next() < .5 ? 1 : 2);
        foreach (var n in residents) Evacuate(n, fire);
        SceneEvent("fire", $"Apartment fire at {resident?.Home.Name ?? TownLayout.CourtNames[site.Id]}", fire.Door, elapsed);
        return true;
    }

    private void Evacuate(Neighbor n, ApartmentFire scene)
    {
        var id = n.Id;
        EndStay(intelligence!, id);
        if (duties.Remove(id)) intelligence!.ReleaseDuty(id);
        ResetJourney(n);
        n.VisitStage = "";
        n.AtWorkstation = false;
        var count = scene.Evacuees.Count;
        var call = count < scene.Calls ? count : -1;
        var site = scene.Site;
        // Keep all three rows on the building side of the parking bays.
        // A turning car's rear corner sweeps beyond its parked footprint.
        var index = count % 16;
        var z = Math.Clamp(site.Z, scene.Building <= 4 ? 77.8 : 54.5, 100);
        var spot = new Point(-site.FacingX * (26.65 + .58 * (count / 16)), z + (index - 7.5) * (scene.Building >= 7 ? .71 : .82));
        var unit = intelligence!.Residents[id].HomeUnit;
        // Windows are interleaved by column, floor and facade in housing.js.
        var floor = scene.Building > 4 ? unit / 3 % 4 : unit < 32 ? unit / 4 % 4 :
            unit < 44 ? (unit - 32) / 3 : unit - 44;
        scene.Evacuees.Add(id, new(elapsed + count * .68, floor, call, spot));
        n.Position = scene.Door;
        Book(n, "evacuation", site.Id, spot);
        intelligence.Assign(id, new("evacuation", "Evacuating the apartment building.", spot.X, spot.Z,
            false, false, false, null, null, site.Id, "evacuate", elapsed + 3600, []));
    }

    private bool MoveEvacuee(Neighbor n)
    {
        var f = fire!;
        if (!f.Evacuees.TryGetValue(n.Id, out var e)) return false;
        var s = f.Site;
        var dt = elapsed - e.Start;
        var outward = new Point(s.FacingX, 0);
        var old = n.Position;
        e.Height = .43;
        e.Pose = "evacuate";
        n.State = "Evacuating the building";
        if (!e.Outside && e.Call >= 0)
        {
            // The deck sits 0.45 above the floor datum. Its outer rail is
            // 1.25 from the wall, 0.92 beyond the entrance waypoint.
            var rail = f.Door + outward * .92;
            var progress = f.LadderAt < 0 ? 0 : Math.Clamp((elapsed - f.LadderAt - e.Call * 16 - 6) / 8, 0, 1);
            // Land on the pavement at the door, beyond the parking strip.
            var foot = f.Door + outward * 2.05 + new Point(0, 1.8);
            n.Position = rail + (foot - rail) * progress;
            e.Height = (e.Call == 0 ? 10.35 : 4.35) * (1 - progress) + .43 * progress;
            n.Yaw = progress > 0 ? -s.FacingX * Math.PI / 2 : s.FacingX * Math.PI / 2;
            n.State = progress == 0 ? "Calling for help from the balcony" : "Descending the rescue ladder";
            e.Pose = progress == 0 ? "help" : "climb";
            if (progress >= 1) e.Outside = true;
        }
        else if (!e.Outside && f.Building >= 5)
        {
            var sign = f.Building >= 7 ? -1 : 1;
            var level = e.Floor - Math.Max(0, dt) / 2.95;
            var lower = Math.Max(-1, (int)Math.Floor(level));
            var x = (lower % 2 == 0 ? -1 : 1) * (1 - 2 * Math.Clamp(level - lower, 0, 1));
            n.Position = new(s.X - s.FacingX * (s.Depth / 2 + .15) + sign * x * 1.1,
                s.Z + sign * (s.Width / 2 + .65));
            e.Height = level < 0 ? .43 + 3.47 * Math.Max(0, 1 + level) : 3.9 + 3 * level;
            n.State = "Descending the fire escape";
            n.Yaw = sign * (lower % 2 == 0 ? -1 : 1) * Math.PI / 2;
            e.Pose = dt < 0 ? "awaitingExit" : "stairs";
            if (level <= -1) e.Outside = true;
        }
        else if (!e.Outside && dt < 0) e.Pose = "awaitingExit";
        else
        {
            e.Outside = true;
            var destination = e.Spot;
            if ((n.Position.X - s.X) * s.FacingX < .15)
                destination = new(s.X + s.FacingX * .6, n.Position.Z);
            var delta = destination - n.Position;
            var next = n.Position + delta.Normalized * Math.Min(delta.Length, FixedStep * 1.65);
            if (!VehicleBlocksStep(n.Position, next)) n.Position = next;
            n.Yaw = Math.Atan2(delta.X, delta.Z);
            if (n.Position.Distance(e.Spot) < .05)
            {
                e.Pose = "watchfire";
                n.State = "Watching the firefighters from the sidewalk";
                n.Yaw = Math.Atan2(s.X - n.Position.X, s.Z - n.Position.Z);
            }
        }
        n.Walking = old.Distance(n.Position) > .001;
        return true;
    }

    private static ActivityPose EvacuationPose(Neighbor n, Evacuee e) =>
        new($"evacuation/{n.Id}", e.Pose, n.Position.X, n.Position.Z, n.Yaw, 0, e.Height);

    // Both trucks drive on the lane graph. Take the through road to the
    // appropriate court, then loop around the next block for the return.
    private void EngineRoute(int index, bool home)
    {
        var f = fire!;
        var c = engines[index];
        var path = new Route();
        path.Add(c.Position);
        var east = f.Site.X > 0;
        int column = east ? 2 : 1;
        int row = f.Building is 5 or 6 ? 3 : f.Building >= 7 ? 5 : 4;
        var sign = row == 3 ? -1 : 1;
        var heading = home ? new Point(0, sign) : new Point(1, 0);
        var route = new List<int>();
        Point finish;
        c.DepartureEnd = c.ManeuverStart = c.ManeuverUntil = c.ManeuverRetry = 0;
        if (!home)
        {
            var merge = new Point(c.Position.X + 4.1, 66 + LaneOffset);
            AddCurve(path, c.Position, c.Position + new Point(0, 9.7), merge - new Point(2.5, 0), merge);
            c.DepartureEnd = path.Length;
            for (int j = 16; j <= 16 + column; j++) route.Add(j);
            if (row == 5) route.Add(20 + column);
            finish = new((east ? 20 : -20) - sign * LaneOffset,
                (row == 5 ? 90 : 66) + sign * (index == 0 ? 13.4 : 7.25));
        }
        else
        {
            int endRow = row == 3 ? 3 : row + 1;
            for (int j = column; j >= 0; j--) route.Add(endRow * 4 + j);
            if (endRow == 6) route.Add(20);
            route.Add(16);
            finish = EngineBays[index];
        }
        for (int j = 0; j < route.Count; j++)
        {
            var node = route[j];
            var next = j == route.Count - 1 ? (home ? new Point(-1, 0) : new Point(0, sign)) :
                (streets[route[j + 1]].Position - streets[node].Position).Normalized;
            AddJunction(path, c, node, heading, next, false);
            heading = next;
        }
        if (home)
        {
            var turn = new Point(finish.X + 3.6, 66 - LaneOffset);
            path.Add(turn);
            AddCurve(path, turn, turn - new Point(3, 0), finish + new Point(0, 6), finish);
        }
        else path.Add(finish);
        c.Route = path;
        c.Distance = c.StopTime = c.Velocity = 0;
        c.ParkingStart = Math.Max(0, path.Length - 5);
        c.Passed.Clear();
        c.Trip = true;
        c.Parking = false;
        c.Status = home ? "Returning" : "Responding";
    }

    private void StepFire()
    {
        var f = fire!;
        if (f.ClearAt < 0)
        {
            foreach (var n in neighbors)
                if (AtAffectedHome(n, f.Building) && !f.Evacuees.ContainsKey(n.Id)) Evacuate(n, f);
        }
        for (int i = 0; i < engines.Length; i++)
        {
            var c = engines[i];
            bool home = f.ClearAt >= 0;
            if (!home && c.Status == "Ready" && elapsed - f.Started >= 3 + i * 3.6)
                EngineRoute(i, false);
            if (home && c.Status == "On scene" && elapsed - f.ClearAt >= 3 + i * 4)
                EngineRoute(i, true);
            if (!c.Trip) continue;
            // The bay exit cuts across the westbound tunnel lane before the
            // engine turns east. Reserve the full curve before entering it.
            if (c.Distance < c.DepartureEnd && !AdmitManeuver(c)) continue;
            MoveCar(c, FixedStep, population);
            if (c.Trip) continue;
            c.Passed.Clear();
            c.Parking = true;
            c.Status = home ? "Ready" : "On scene";
            if (home) c.Yaw = 0;
            else if (i == 1) f.LadderAt = elapsed;
        }
        if (f.ClearAt >= 0)
        {
            if (engines.All(c => c.Status == "Ready")) EndFire();
            return;
        }
        if (f.WaterAt < 0 && engines.All(c => c.Status == "On scene"))
        {
            f.WaterAt = elapsed + 2.5;
            SceneEvent("fire", "Firefighters are extinguishing the apartment fire", f.Door, f.Started);
        }
        if (f.WaterAt >= 0 && elapsed - f.WaterAt >= WaterDuration - 1e-7)
        {
            f.ClearAt = elapsed;
            SceneEvent("fire", "Apartment fire extinguished", f.Door, f.Started, true);
            ReleaseEvacuees(f);
        }
    }

    private void ReleaseEvacuees(ApartmentFire f)
    {
        foreach (var id in f.Evacuees.Keys)
        {
            var n = neighbors[id];
            if (duties.GetValueOrDefault(id)?.Kind == "evacuation") duties.Remove(id);
            intelligence!.ReleaseDuty(id);
            ResetJourney(n);
            n.VisitStage = "";
            n.Node = NearestWalkNode(n.Position);
            intelligence.ResumeFromPavement(id, n.Position.X, n.Position.Z, "The fire is out");
        }
        f.Evacuees.Clear();
        dayChanged = true;
    }

    private void EndFire()
    {
        ReleaseEvacuees(fire!);
        for (int i = 0; i < engines.Length; i++)
        {
            var c = engines[i];
            c.Passed.Clear();
            c.Trip = false;
            c.Parking = true;
            c.Position = EngineBays[i];
            c.Yaw = c.Velocity = 0;
            c.Status = "Ready";
        }
        fire = null;
    }

    private FirePose? FireSnapshot()
    {
        if (fire is not { } f) return null;
        var age = elapsed - f.Started;
        var lift = f.LadderAt < 0 ? 0 : elapsed - f.LadderAt;
        var index = Math.Min(f.Calls - 1, (int)(lift / 16));
        var water = f.WaterAt < 0 ? -1 : Math.Clamp((elapsed - f.WaterAt) / WaterDuration, -1, 1);
        return new(f.Site.Id, f.Unit, age, f.ClearAt >= 0 ? 1 : water, index, index < 0 ? 0 : lift - index * 16,
            engines.Select((c, i) => new EnginePose(c.Position.X, c.Position.Z, c.Yaw, c.Velocity,
                c.Trip ? f.ClearAt >= 0 ? "Returning" : "Responding" : c.Status,
                f.ClearAt < 0 ? Math.Clamp(age / 2, 0, 1) : c.Status == "Ready" ? 0 : 1)).ToArray());
    }
}
