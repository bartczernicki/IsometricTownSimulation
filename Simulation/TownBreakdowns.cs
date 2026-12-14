namespace Americana.Simulation;

public sealed partial class TownSimulation
{
    // An inspection keeps the original trip and parking reservation. Only the
    // actual driver leaves the car. The door-to-fender strip stays reserved.
    private sealed class Inspection(Car car, Point door, Point engine, double yaw)
    {
        public readonly Car Car = car;
        public readonly Point Door = door, Engine = engine;
        public readonly double Yaw = yaw;
        public double Age, Hood, Progress;
        public string Stage = "stepping out";
    }

    private readonly Dictionary<int, Inspection> inspections = [];

    private int FaultPriority(int id)
    {
        var c = cars[id];
        if (id == serviceCar || c.Kind == "bicycle" || c.ManeuverUntil > c.Distance || c.Reversing ||
            c.Boarding > 0 || c.AwaitingBay || inspections.ContainsKey(c.OwnerId)) return 0;
        if (!c.Trip) return c.Occupants.Count == 0 && ClockHour is >= 6 and < 22 ? 1 : 0;
        if (c.Occupants.Count == 0 || c.Distance < c.DepartureEnd || c.Distance >= c.ParkingStart ||
            streets.Any(s => s.Position.Distance(c.Position) < 8)) return 0;
        return 2;
    }

    private void TryInspect(Car c)
    {
        if (c.Kind == "bicycle" || c.Id == serviceCar || c.OwnerId >= population || c.Velocity > .001 ||
            !c.Occupants.Contains(c.OwnerId) || streets.Any(s => s.Position.Distance(c.Position) < 7)) return;
        var hull = VehicleHull(c.Position, c.Yaw, c.Kind);
        // Match the signed lane and bay offset in BuildParkingAndLanes.
        // The hull's positive side points back toward the center line.
        var curb = hull.Side * -1;
        var door = c.Position + curb * 1.64 - hull.Forward * .42;
        var engine = door + hull.Forward * 1.86;
        for (var i = 0; i <= 6; i++)
        {
            var p = door + hull.Forward * (.31 * i);
            if (TownLayout.Obstacles.Any(b => p.X > b.MinX - .35 && p.X < b.MaxX + .35 &&
                p.Z > b.MinZ - .35 && p.Z < b.MaxZ + .35) ||
                NearbyCars(p, 6).Any(other => other != c && VehicleClearance(p, other) < .8) ||
                NearbyResidents(p, 2).Any(n => n.Position.Distance(p) < .8)) return;
        }
        var driver = neighbors[c.OwnerId];
        inspections.Add(driver.Id, new(c, door, engine, c.Yaw + Math.PI / 2));
        c.Occupants.Remove(driver.Id);
        driver.VehicleId = null;
        driver.Position = door;
        driver.Path.Clear();
        driver.Detour.Clear();
        driver.GoalNode = -1;
        driver.Revision++;
        driver.Yaw = c.Yaw;
        driver.State = "Stepping out to check the motor";
        driver.Walking = false;
    }

    private bool ReservedForInspection(Car moving, Point point, double yaw)
    {
        if (inspections.Count == 0) return false;
        foreach (var stop in inspections.Values)
        {
            if (moving == stop.Car) continue;
            if (PointInsideVehicle(stop.Door, point, yaw, moving.Kind) ||
                PointInsideVehicle(stop.Engine, point, yaw, moving.Kind) ||
                PointInsideVehicle((stop.Door + stop.Engine) * .5, point, yaw, moving.Kind)) return true;
        }
        return false;
    }

    private void MoveInspector(Neighbor n, Inspection stop, double dt)
    {
        var car = stop.Car;
        stop.Age += dt;
        n.Activity = "Roadside inspection";
        if (car.Broken && stop.Age < 1) return;
        if (!car.Broken && stop.Hood > 0)
        {
            n.State = "Closing the hood";
            stop.Stage = "closing";
            stop.Hood = Math.Max(0, stop.Hood - dt / 1.35);
            return;
        }
        var target = car.Broken ? stop.Engine : stop.Door;
        var delta = target - n.Position;
        if (delta.Length > .01)
        {
            stop.Stage = car.Broken ? "walking to hood" : "returning";
            n.State = car.Broken ? "Walking to the engine" : "Returning to the driver’s seat";
            var next = n.Position + delta.Normalized * Math.Min(delta.Length, dt * n.Pace);
            if (NearbyCars(next, 6).Any(other => other != car && InsideVehicle(next, other))) return;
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

    private void RetireInspections()
    {
        if (inspections.Count == 0) return;
        foreach (var (id, stop) in inspections.ToArray())
        {
            var car = stop.Car;
            if (id < population && car.Id < traffic) continue;
            // Let the ordinary density-retirement code release the trip and
            // move the owner to a safe sidewalk, just as if still seated.
            car.Occupants.Add(id);
            neighbors[id].VehicleId = car.Id;
            inspections.Remove(id);
        }
    }
}
