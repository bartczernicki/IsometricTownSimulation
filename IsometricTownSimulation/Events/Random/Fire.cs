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

    /// <summary>
    /// Checks whether the resident still has an evacuation duty, including the wait
    /// at the assembly point. The duty ends before the engines return to the station.
    /// </summary>
    /// <param name="id">The resident ID to look up.</param>
    /// <returns><see langword="true"/> while the resident belongs to the active evacuation.</returns>
    internal bool IsEvacuating(int id) => Current?.Evacuees.ContainsKey(id) == true;

    /// <summary>
    /// Includes tenants inside or entering the affected home. Residents in vehicles
    /// or on police duty remain under their current controller.
    /// </summary>
    /// <param name="n">The resident to check.</param>
    /// <param name="building">The court number under alarm.</param>
    /// <returns><see langword="true"/> if the resident is home and available for evacuation.</returns>
    private bool AtAffectedHome(Resident n, int building) =>
        town.Homes.HomeBuilding(n.Id) == building && town.Homes.AtHomeDoor(n) &&
        n.VehicleId == null && n.VisitStage is "inside" or "entering" && !town.Police.IsPoliceDuty(n.Id);

    /// <summary>
    /// Validates the player's apartment court ID before starting a fire there.
    /// At a vacant court the fire starts at a street-facing window.
    /// </summary>
    /// <param name="buildingId">The layout ID of the apartment court selected by the player.</param>
    /// <returns><see langword="false"/> for an unknown court or an ongoing response.</returns>
    internal bool TryStart(string buildingId) =>
        buildingId != null && TownLayout.CourtNames.ContainsKey(buildingId) &&
        int.TryParse(buildingId.AsSpan("home-".Length), out var building) && TryStart(building);

    /// <summary>
    /// Starts an apartment fire, selects up to two tenants for ladder rescue,
    /// and begins evacuating eligible tenants in the affected building.
    /// </summary>
    /// <param name="building">
    /// A court number, or a negative value to pick a random eligible tenant's home.
    /// An explicitly selected court can be vacant.
    /// </param>
    /// <returns>
    /// <see langword="false"/> if the previous response is still active or a random
    /// alarm has no eligible tenant. Otherwise, <see langword="true"/>.
    /// </returns>
    internal bool TryStart(int building = -1)
    {
        if (Current != null) return false;
        var occupied = town.ActiveResidents.Where(n => town.Homes.HomeBuilding(n.Id) >= 3 &&
            (building < 0 || town.Homes.HomeBuilding(n.Id) == building) && AtAffectedHome(n, town.Homes.HomeBuilding(n.Id))).ToArray();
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

    /// <summary>
    /// Interrupts the resident's routine, assigns a staggered evacuation start time,
    /// and directs them to their assembly point to await the all clear.
    /// </summary>
    /// <param name="n">The tenant whose journey and duties the alarm interrupts.</param>
    /// <param name="scene">The fire response that assigns the exit route and waiting position.</param>
    private void Evacuate(Resident n, ApartmentFire scene)
    {
        var id = n.Id;
        town.Events.BeginEvacuation(n);
        var count = scene.Evacuees.Count;
        var call = count < scene.Calls ? count : -1;
        var site = scene.Site;
        var spot = scene.AssemblyPoint(count);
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

    /// <summary>
    /// Updates the resident's position, pose, and activity as they leave the building,
    /// walk to their assembly point, and wait there for the all clear.
    /// </summary>
    /// <param name="n">The resident to advance if enrolled in the evacuation.</param>
    /// <returns>
    /// <see langword="true"/> if the resident is part of the current evacuation,
    /// even while stationary, or <see langword="false"/> otherwise.
    /// </returns>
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
            var destination = f.AssemblyWaypoint(n.Position, e.Spot);
            var delta = destination - n.Position;
            var next = n.Position + delta.Normalized * Math.Min(delta.Length, FixedStep * 1.65);
            // Once off the ladder or stairs, use the same pavement clearance as other walkers.
            if (town.SceneGeometry.WalkingPathClear(n.Position, next) &&
                !town.Society.VehicleBlocksStep(n.Position, next)) n.Position = next;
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

    /// <summary>
    /// Reports the resident's current evacuation pose and height above ground.
    /// </summary>
    /// <param name="n">The resident being drawn.</param>
    /// <returns>The evacuation pose, or <see langword="null"/> if the resident has no evacuation assignment.</returns>
    internal ActivityPose? EvacuationPose(Resident n) =>
        Current?.Evacuees.TryGetValue(n.Id, out var e) == true
            ? new($"evacuation/{n.Id}", e.Pose, n.Position.X, n.Position.Z, n.Yaw, 0, e.Height)
            : null;

    /// <summary>
    /// Both trucks drive on the lane graph. Take the through road to the
    /// appropriate court, then loop around the next block for the return.
    /// </summary>
    /// <param name="index">Zero for the lead engine or one for the ladder truck.</param>
    /// <param name="home"><see langword="true"/> to return to the station, or <see langword="false"/> to respond to the alarm.</param>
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

    /// <summary>
    /// Advances the fire response by one simulation step, including tenants who
    /// arrive home during the alarm and the staggered departure of both engines.
    /// </summary>
    /// <remarks>
    /// Water starts only after both engines arrive. The all clear releases residents
    /// immediately, but the next alarm must wait until both engines return to their bays.
    /// </remarks>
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
            {
                // The first engine parks beyond the ladder truck. If its bay exit
                // is blocked, keep the ladder in its bay until the lead has merged.
                if (i > 0 && engines[0].Distance < engines[0].DepartureEnd) continue;
                EngineRoute(i, false);
            }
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

    /// <summary>
    /// Ends each evacuation duty and lets residents choose their next activity
    /// from their current position on the walking network.
    /// </summary>
    /// <param name="f">The response whose evacuation assignments should be cleared.</param>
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

    /// <summary>
    /// Clears the incident and returns both engines directly to their bays.
    /// A reset before the all clear interrupts any remaining evacuation duties.
    /// </summary>
    internal void Reset()
    {
        if (Current is not { } f) return;
        ReleaseEvacuees(f);
        foreach (var node in town.Reservations.Where(r => r.Value.Car >= Visitors.FirstEngine).Select(r => r.Key).ToArray())
            town.ReleaseIntersection(node);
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

    /// <summary>
    /// Captures rescue timing, water progress, and both engine positions for the renderer.
    /// </summary>
    /// <returns>The response state through the return trip, or <see langword="null"/> once both engines are back.</returns>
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
