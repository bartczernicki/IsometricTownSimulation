using IsometricTownSimulation.Activities;
using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Layouts;
using IsometricTownSimulation.Residents;
using IsometricTownSimulation.Services.Police;
using IsometricTownSimulation.Transportation.Recovery;
using IsometricTownSimulation.Transportation.Vehicles;

namespace IsometricTownSimulation.Events.Random;

/// <summary>
/// Selects vehicles eligible for a breakdown and guides a stalled car clear of the junction.
/// The driver checks the engine, then returns to the vehicle or continues on foot
/// when the garage takes over the repair.
/// </summary>
internal sealed class Breakdowns(TownSimulation town)
{
    private readonly HashSet<int> brokenVehicles = [];
    private readonly Dictionary<int, Inspection> inspections = [];

    internal bool HasBreakdowns => brokenVehicles.Count != 0;
    internal bool IsBroken(int id) => brokenVehicles.Contains(id);
    internal void ClearBreakdown(int id) => brokenVehicles.Remove(id);
    internal bool IsInspecting(int id) => inspections.ContainsKey(id);
    internal Inspection? FindInspection(int id) => inspections.GetValueOrDefault(id);
    internal void CancelInspection(int id) => inspections.Remove(id);
    internal int InspectionCount => inspections.Count;

    /// <summary>
    /// Rebuilds the set of stalled vehicles from unresolved breakdowns that have yet to expire.
    /// </summary>
    internal void Update()
    {
        brokenVehicles.Clear();
        foreach (var incident in town.Brain.Events)
            if (incident is { Kind: "breakdown", TargetId: int id, Resolved: false } && incident.Expires > town.Elapsed)
                brokenVehicles.Add(id);
    }

    /// <summary>
    /// Coasts a stalled vehicle clear of a junction, then stops it for inspection.
    /// Keeps it stationary until the driver finishes inspecting it.
    /// </summary>
    /// <param name="car">The vehicle whose breakdown state and movement are updated.</param>
    /// <param name="dt">The duration of this step in simulation seconds.</param>
    /// <returns><see langword="true"/> when the breakdown or inspection takes over vehicle movement for this step.</returns>
    internal bool HandleVehicle(Car car, double dt)
    {
        car.Broken = brokenVehicles.Contains(car.Id);
        if (IsInspecting(car.OwnerId))
        {
            car.Status = town.Resident(car.OwnerId).State;
            car.Velocity = 0;
            return true;
        }
        if (car.Broken)
        {
            if (car.Trip && car.Passed.Any(id => car.Position.Distance(town.StreetPosition(id)) < 9))
            {
                town.MoveCar(car, dt, town.Population);
                car.Status = "Coasting clear of the junction";
                foreach (var occupant in car.Occupants) town.Resident(occupant).Position = car.Position;
            }
            else
            {
                car.ManeuverUntil = 0;
                car.Velocity = Math.Max(0, car.Velocity - 5.5 * dt);
                car.Status = "Breakdown · waiting for assistance";
                if (car.Velocity == 0 && car.Occupants.Count > 0) TryInspect(car);
            }
            return true;
        }
        return false;
    }

    /// <summary>
    /// Checks whether the garage can recover a moving vehicle if it breaks down.
    /// </summary>
    /// <param name="id">The candidate vehicle ID.</param>
    /// <returns>A priority of two for an eligible vehicle or zero to exclude it.</returns>
    internal int FaultPriority(int id)
    {
        var c = town.Vehicle(id);
        if (id is VehicleRecovery.Wrecker or PoliceDispatch.Wagon || !town.Recovery.WorkshopAvailable || !town.RoadTraffic.Driving(c) ||
            c.Kind == "bicycle" || !town.Recovery.CanRecover(c) || town.Recovery.HasRepair(id)) return 0;
        return 2;
    }

    /// <summary>
    /// Samples the path from the curbside door to the engine for obstacles, vehicles and pedestrians.
    /// </summary>
    /// <param name="c">The stalled vehicle to exclude from clearance checks.</param>
    /// <param name="door">The driver's starting position beside the door.</param>
    /// <param name="forward">The unit vector pointing toward the front of the vehicle.</param>
    /// <returns><see langword="true"/> if every sample leaves room for the driver.</returns>
    internal bool InspectionClear(Car c, Point door, Point forward)
    {
        if (!town.SceneGeometry.WalkingPathClear(door, door + forward * 1.86)) return false;
        for (var i = 0; i <= 6; i++)
        {
            var p = door + forward * (.31 * i);
            if (TownLayout.Obstacles.Any(b => p.X > b.MinX - .35 && p.X < b.MaxX + .35 &&
                p.Z > b.MinZ - .35 && p.Z < b.MaxZ + .35) ||
                town.Society.NearbyCars(p, 6).Any(other => other != c && Society.VehicleClearance(p, other) < .8) ||
                town.Society.NearbyResidents(p, 2).Any(n => n.Position.Distance(p) < .8)) return false;
        }
        return true;
    }

    /// <summary>
    /// Moves the owner out of a stopped vehicle and reserves a path to the engine
    /// when the vehicle is away from junctions and the curbside path is clear.
    /// </summary>
    /// <param name="c">The vehicle whose owner may begin an inspection.</param>
    internal void TryInspect(Car c)
    {
        if (c.Kind == "bicycle" || town.Fuel.AtFuelService(c.Id) || c.OwnerId >= town.Population || c.Velocity > .001 ||
            !c.Occupants.Contains(c.OwnerId) || town.NearJunction(c.Position)) return;
        var hull = Society.VehicleHull(c.Position, c.Yaw, c.Kind);
        // Match the signed lane and bay offset in BuildParkingAndLanes.
        // The hull's positive side points back toward the center line.
        var curb = hull.Side * -1;
        var door = c.Position + curb * 1.64 - hull.Forward * .42;
        var engine = door + hull.Forward * 1.86;
        if (!InspectionClear(c, door, hull.Forward)) return;
        var driver = town.Resident(c.OwnerId);
        inspections.Add(driver.Id, new(c, door, engine, c.Yaw + Math.PI / 2));
        c.Occupants.Remove(driver.Id);
        driver.VehicleId = null;
        driver.Position = door;
        driver.Path = ArraySegment<int>.Empty;
        driver.Detour.Clear();
        driver.GoalNode = -1;
        driver.Revision++;
        driver.Yaw = c.Yaw;
        driver.State = "Stepping out to check the motor";
        driver.Walking = false;
    }

    /// <summary>
    /// Checks whether a proposed vehicle position would obstruct another driver's inspection.
    /// </summary>
    /// <param name="moving">The moving vehicle, excluded from checks against its own inspection.</param>
    /// <param name="hull">The proposed vehicle footprint.</param>
    /// <returns><see langword="true"/> if the footprint covers the door, engine or midpoint of an inspection path.</returns>
    internal bool ReservedForInspection(Car moving, in BodyHull hull)
    {
        if (inspections.Count == 0) return false;
        foreach (var stop in inspections.Values)
        {
            if (moving == stop.Car) continue;
            if (Society.PointInsideVehicle(stop.Door, hull) || Society.PointInsideVehicle(stop.Engine, hull) ||
                Society.PointInsideVehicle((stop.Door + stop.Engine) * .5, hull)) return true;
        }
        return false;
    }

    /// <summary>
    /// Advances a resident's roadside inspection when one is active.
    /// </summary>
    /// <param name="n">The resident whose movement is being processed.</param>
    /// <param name="dt">The duration of this step in simulation seconds.</param>
    /// <returns><see langword="true"/> if the inspection handled this step, including its final step.</returns>
    internal bool TryMoveInspector(Resident n, double dt)
    {
        if (!inspections.TryGetValue(n.Id, out var stop)) return false;
        MoveInspector(n, stop, dt);
        return true;
    }

    /// <summary>
    /// Directs the driver to the hood, then back to the seat when the fault clears
    /// or on to the recovery service when the garage takes over.
    /// </summary>
    /// <param name="n">The driver inspecting the vehicle.</param>
    /// <param name="stop">The inspection path, elapsed time and hood position to update.</param>
    /// <param name="dt">The duration of this step in simulation seconds.</param>
    private void MoveInspector(Resident n, Inspection stop, double dt)
    {
        var car = stop.Car;
        stop.Age += dt;
        n.Activity = "Roadside inspection";
        if (car.Broken && stop.Age < 1) return;
        var leaving = stop.Age >= 10 && town.Recovery.HasRepair(car.Id);
        if ((!car.Broken || leaving) && stop.Hood > 0)
        {
            n.State = "Closing the hood";
            stop.Stage = "closing";
            stop.Hood = Math.Max(0, stop.Hood - dt / 1.35);
            return;
        }
        if (leaving)
        {
            inspections.Remove(n.Id);
            town.Recovery.ReleaseDriver(car.Id, n);
            return;
        }
        var target = car.Broken ? stop.Engine : stop.Door;
        var delta = target - n.Position;
        if (delta.Length > .01)
        {
            stop.Stage = car.Broken ? "walking to hood" : "returning";
            n.State = car.Broken ? "Walking to the engine" : "Returning to the driver’s seat";
            var next = n.Position + delta.Normalized * Math.Min(delta.Length, dt * n.Pace);
            if (!town.SceneGeometry.WalkingPathClear(n.Position, next) || town.Society.VehicleBlocksStep(n.Position, next, car)) return;
            n.Walking = true;
            n.Position = next;
            n.Yaw = Math.Atan2(delta.X, delta.Z);
            return;
        }
        if (!car.Broken)
        {
            n.VehicleId = car.Id;
            car.Occupants.Add(n.Id);
            n.Position = car.Position;
            n.Yaw = car.Yaw;
            n.Revision++;
            n.State = "Continuing the journey";
            inspections.Remove(n.Id);
            return;
        }
        n.Yaw = stop.Yaw;
        stop.Hood = Math.Min(1, stop.Hood + dt / 1.7);
        stop.Progress = (stop.Progress + dt / 12) % 1;
        stop.Stage = stop.Hood < 1 ? "lifting" : "inspecting";
        n.State = stop.Hood < 1 ? "Lifting the hood" : stop.Progress switch
        {
            < .56 => "Looking under the hood",
            < .76 => "Wiping a brow",
            _ => "Looking down the road for help"
        };
    }

    /// <summary>
    /// Selects the animation and progress for a stationary stage of an inspection.
    /// </summary>
    /// <param name="driver">The driver being drawn.</param>
    /// <returns>The current pose, or <see langword="null"/> while walking or outside an inspection.</returns>
    internal ActivityPose? InspectionPose(Resident driver)
    {
        if (inspections.TryGetValue(driver.Id, out var stop) && stop.Stage is "stepping out" or "lifting" or "inspecting" or "closing")
        {
            return new("motor-" + stop.Car.Id, stop.Stage, driver.Position.X, driver.Position.Z,
                driver.Yaw, stop.Stage switch
                {
                    "stepping out" => stop.Age,
                    "inspecting" => stop.Progress,
                    _ => stop.Hood
                });
        }
        return null;
    }

    /// <summary>
    /// Reunites drivers with their vehicles before a population or traffic reduction
    /// so normal trip cleanup can release each driver safely.
    /// </summary>
    internal void RetireInspections()
    {
        if (inspections.Count == 0) return;
        foreach (var (id, stop) in inspections.ToArray())
        {
            var car = stop.Car;
            if (id < town.Population && car.Id < town.Traffic) continue;
            // Let the ordinary density-retirement code release the trip and
            // move the owner to a safe sidewalk, just as if still seated.
            car.Occupants.Add(id);
            town.Resident(id).VehicleId = car.Id;
            inspections.Remove(id);
        }
    }
}
