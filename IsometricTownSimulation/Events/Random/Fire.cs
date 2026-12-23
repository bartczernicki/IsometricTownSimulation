using IsometricTownSimulation.Activities;
using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Housing;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Layouts;
using IsometricTownSimulation.Residents;
using IsometricTownSimulation.Services.Fire;
using IsometricTownSimulation.Transportation.Parking;
using IsometricTownSimulation.Transportation.Roads;
using IsometricTownSimulation.Transportation.Vehicles;
using static IsometricTownSimulation.TownSimulation;

namespace IsometricTownSimulation.Events.Random;

/// <summary>
/// Responds to an apartment fire triggered by a random alarm or a player.
/// Residents evacuate while two engines travel to the building, rescue
/// stranded tenants and put out the fire. Both engines must return before
/// the next alarm can start.
/// </summary>
internal sealed class Fire(TownSimulation town, SeededRandom random, Action<ApartmentFire, string, bool> report)
{
    private const double WaterDuration = 2 / TownHoursPerSecond;
    private static readonly Point[] EngineBays = [new(-62.125, 56.6), new(-68, 56.6)];
    private readonly Car[] engines = EngineBays.Select((bay, i) => new Car
    {
        Id = Visitors.FirstEngine + i, Kind = "fire", Position = bay, Parking = true, Cruise = 5.1, Status = "Ready"
    }).ToArray();

    internal ApartmentFire? Current { get; private set; }
    internal IReadOnlyList<Car> Engines => engines;
    internal bool IsEvacuating(int id) => Current?.Evacuees.ContainsKey(id) == true;

    private bool AtAffectedHome(Resident n, int building) =>
        town.Homes.HomeBuilding(n.Id) == building && town.Homes.AtHomeDoor(n) &&
        n.VehicleId == null && n.VisitStage is "inside" or "entering" && !town.Police.IsPoliceDuty(n.Id);

    internal bool TryStart(string buildingId) =>
        buildingId != null && TownLayout.CourtNames.ContainsKey(buildingId) &&
        int.TryParse(buildingId.AsSpan("home-".Length), out var building) && TryStart(building);

    internal bool TryStart(int building = -1)
    {
        if (Current != null) return false;
        var occupied = town.ActiveResidents.Where(n => town.Homes.HomeBuilding(n.Id) >= 3 &&
            (building < 0 || town.Homes.HomeBuilding(n.Id) == building) && AtAffectedHome(n, town.Homes.HomeBuilding(n.Id))).ToArray();
        // Random alarms need an occupant. A player can also pick a vacant
        // court, in which case the alarm starts at a street-facing window.
        if (occupied.Length == 0 && building < 0) return false;
        var tenant = occupied.Length == 0 ? null : occupied[(int)(random.Next() * occupied.Length)];
        if (tenant != null) building = town.Homes.HomeBuilding(tenant.Id);
        var site = town.Layout.Sites.Single(s => s.Id == $"home-{building}");
        var resident = tenant == null ? null : town.Brain.Residents[tenant.Id];
        Current = new(site, building, resident?.HomeUnit ?? 0, town.Elapsed);
        var residents = occupied.Where(n => town.Homes.HomeBuilding(n.Id) == building).OrderBy(_ => random.Next()).ToArray();
        Current.Calls = Math.Min(residents.Length, random.Next() < .5 ? 1 : 2);
        foreach (var n in residents) Evacuate(n, Current);
        report(Current, $"Apartment fire at {resident?.Home.Name ?? TownLayout.CourtNames[site.Id]}", false);
        return true;
    }

    private void Evacuate(Resident n, ApartmentFire scene)
    {
        var id = n.Id;
        town.Events.BeginEvacuation(n);
        var count = scene.Evacuees.Count;
        var call = count < scene.Calls ? count : -1;
        var site = scene.Site;
        // Keep all three rows on the building side of the parking bays.
        // A turning car's rear corner sweeps beyond its parked footprint.
        var index = count % 16;
        var z = Math.Clamp(site.Z, scene.Building <= 4 ? 77.8 : 54.5, 100);
        var spot = new Point(-site.FacingX * (26.65 + .58 * (count / 16)), z + (index - 7.5) * (scene.Building >= 7 ? .71 : .82));
        var unit = town.Brain.Residents[id].HomeUnit;
        // Windows are interleaved by column, floor and facade in housing.js.
        var floor = scene.Building > 4 ? unit / 3 % 4 : unit < 32 ? unit / 4 % 4 :
            unit < 44 ? (unit - 32) / 3 : unit - 44;
        scene.Evacuees.Add(id, new(town.Elapsed + count * .68, floor, call, spot));
        n.Position = scene.Door;
        var evacuation = town.Events.BookEvacuation(n, site.Id, spot,
            new("Apartment fire", "Evacuate immediately and wait for the all clear.",
                EventId: Incidents.SceneId("fire", scene.Started), Eligibility: "At home in the affected building"));
        evacuation.Assign(town.Brain, new("evacuation", "Evacuating the apartment building.", spot.X, spot.Z,
            false, false, false, null, null, site.Id, "evacuate", town.Elapsed + 3600, []));
    }

    internal bool MoveEvacuee(Resident n)
    {
        if (Current is not { } f || !f.Evacuees.TryGetValue(n.Id, out var e)) return false;
        var s = f.Site;
        var dt = town.Elapsed - e.Start;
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
            var progress = f.LadderAt < 0 ? 0 : Math.Clamp((town.Elapsed - f.LadderAt - e.Call * 16 - 6) / 8, 0, 1);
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
            if (!town.Society.VehicleBlocksStep(n.Position, next)) n.Position = next;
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

    internal ActivityPose? EvacuationPose(Resident n) =>
        Current?.Evacuees.TryGetValue(n.Id, out var e) == true
            ? new($"evacuation/{n.Id}", e.Pose, n.Position.X, n.Position.Z, n.Yaw, 0, e.Height)
            : null;

    // Both trucks drive on the lane graph. Take the through road to the
    // appropriate court, then loop around the next block for the return.
    private void EngineRoute(int index, bool home)
    {
        var f = Current!;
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
            var merge = new Point(c.Position.X + 4.1, 66 + ParkingManager.LaneOffset);
            Society.AddCurve(path, c.Position, c.Position + new Point(0, 9.7), merge - new Point(2.5, 0), merge);
            c.DepartureEnd = path.Length;
            for (int j = 16; j <= 16 + column; j++) route.Add(j);
            if (row == 5) route.Add(20 + column);
            finish = new((east ? 20 : -20) - sign * ParkingManager.LaneOffset,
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
                (town.StreetPosition(route[j + 1]) - town.StreetPosition(node)).Normalized;
            town.Society.AddJunction(path, c, node, heading, next, false);
            heading = next;
        }
        if (home)
        {
            var turn = new Point(finish.X + 3.6, 66 - ParkingManager.LaneOffset);
            path.Add(turn);
            Society.AddCurve(path, turn, turn - new Point(3, 0), finish + new Point(0, 6), finish);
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

    internal void Step()
    {
        if (Current is not { } f) return;
        if (f.ClearAt < 0)
        {
            for (var id = 0; id < town.Population; id++)
            {
                var n = town.Resident(id);
                if (AtAffectedHome(n, f.Building) && !f.Evacuees.ContainsKey(n.Id)) Evacuate(n, f);
            }
        }
        for (int i = 0; i < engines.Length; i++)
        {
            var c = engines[i];
            bool home = f.ClearAt >= 0;
            if (!home && c.Status == "Ready" && town.Elapsed - f.Started >= 3 + i * 3.6)
                EngineRoute(i, false);
            if (home && c.Status == "On scene" && town.Elapsed - f.ClearAt >= 3 + i * 4)
                EngineRoute(i, true);
            if (!c.Trip) continue;
            // The bay exit cuts across the westbound tunnel lane before the
            // engine turns east. Reserve the full curve before entering it.
            if (c.Distance < c.DepartureEnd && !town.Maneuvers.AdmitManeuver(c)) continue;
            town.MoveCar(c, FixedStep, town.Population);
            if (c.Trip) continue;
            c.Passed.Clear();
            c.Parking = true;
            c.Status = home ? "Ready" : "On scene";
            if (home) c.Yaw = 0;
            else if (i == 1) f.LadderAt = town.Elapsed;
        }
        if (f.ClearAt >= 0)
        {
            if (engines.All(c => c.Status == "Ready")) Reset();
            return;
        }
        if (f.WaterAt < 0 && engines.All(c => c.Status == "On scene"))
        {
            f.WaterAt = town.Elapsed + 2.5;
            report(f, "Firefighters are extinguishing the apartment fire", false);
        }
        if (f.WaterAt >= 0 && town.Elapsed - f.WaterAt >= WaterDuration - 1e-7)
        {
            f.ClearAt = town.Elapsed;
            report(f, "Apartment fire extinguished", true);
            ReleaseEvacuees(f);
        }
    }

    private void ReleaseEvacuees(ApartmentFire f)
    {
        foreach (var id in f.Evacuees.Keys)
        {
            var n = town.Resident(id);
            town.Events.ReleaseEvacuation(id, f);
            Homes.ResetJourney(n);
            n.VisitStage = "";
            n.Node = town.WalkDetours.NearestWalkNode(n.Position);
            town.Brain.ResumeFromPavement(id, n.Position.X, n.Position.Z, "The fire is out");
        }
        f.Evacuees.Clear();
        town.Schedule.RequestRefresh();
    }

    internal void Reset()
    {
        if (Current is not { } f) return;
        ReleaseEvacuees(f);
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
        Current = null;
    }

    internal FirePose? Snapshot()
    {
        if (Current is not { } f) return null;
        var age = town.Elapsed - f.Started;
        var lift = f.LadderAt < 0 ? 0 : town.Elapsed - f.LadderAt;
        var index = Math.Min(f.Calls - 1, (int)(lift / 16));
        var water = f.WaterAt < 0 ? -1 : Math.Clamp((town.Elapsed - f.WaterAt) / WaterDuration, -1, 1);
        return new(f.Site.Id, f.Unit, age, f.ClearAt >= 0 ? 1 : water, index, index < 0 ? 0 : lift - index * 16,
            engines.Select((c, i) => new EnginePose(c.Position.X, c.Position.Z, c.Yaw, c.Velocity,
                c.Trip ? f.ClearAt >= 0 ? "Returning" : "Responding" : c.Status,
                f.ClearAt < 0 ? Math.Clamp(age / 2, 0, 1) : c.Status == "Ready" ? 0 : 1)).ToArray());
    }
}
