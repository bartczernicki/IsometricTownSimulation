namespace Americana.Simulation;

public sealed partial class TownSimulation
{
    // Only the actual driver leaves the car. Reserve the door-to-fender strip
    // while the hood is up, then release the owner to continue on foot.
    private sealed class Inspection(Car car, Point door, Point engine, double yaw)
    {
        public readonly Car Car = car;
        public readonly Point Door = door, Engine = engine;
        public readonly double Yaw = yaw;
        public double Age, Hood, Progress;
        public string Stage = "stepping out";
    }

    private readonly Dictionary<int, Inspection> inspections = [];

    private bool TripInProgress(int id)
    {
        if (id < 0 || id >= traffic) return false;
        var c = cars[id];
        return c.Trip && !c.Pending && c.OwnerId >= 0 && c.OwnerId < population &&
            (c.Occupants.Contains(c.OwnerId) && neighbors[c.OwnerId].VehicleId == id ||
             inspections.TryGetValue(c.OwnerId, out var inspection) && inspection.Car == c);
    }

    // Only count the straight road portion of an occupied trip. Leaving a
    // bay or waiting for the attendant is part of a stop, not a traffic queue.
    private bool Driving(Car c) => TripInProgress(c.Id) && !c.Broken && !c.Parking && !c.AwaitingBay &&
        !c.Reversing && c.Boarding <= 0 && c.Id != serviceCar && !inspections.ContainsKey(c.OwnerId) &&
        c.ManeuverUntil <= c.Distance && c.Distance >= c.DepartureEnd && c.Distance < c.ParkingStart;

    private Intelligence.IntelligenceWorld.Approach? QueueApproach(int id)
    {
        var car = cars[id];
        if (!Driving(car)) return null;
        var forward = new Point(Math.Sin(car.Yaw), Math.Cos(car.Yaw));
        foreach (var lane in lanes)
        {
            var direction = lane.Direction;
            if (forward.X * direction.X + forward.Z * direction.Z < .98) continue;
            var offset = car.Position - streets[lane.From].Position;
            var along = offset.X * direction.X + offset.Z * direction.Z;
            var across = offset.Z * direction.X - offset.X * direction.Z;
            if (along < 4.4 || along > lane.Length - 4.4 || Math.Abs(across - LaneOffset) > .65) continue;
            // Each car must have waited through a full green. A partial green
            // at arrival, amber or all-red alone cannot trigger a bulletin.
            var wait = TownLayout.HasSignal(lane.To)
                ? GreenOpportunity(elapsed, lane.To, direction.X != 0) : 8;
            return new(lane.Id, along, across, wait);
        }
        return null;
    }

    private static double GreenOpportunity(double elapsed, int node, bool eastWest)
    {
        var site = TownLayout.SignalAt(node);
        var clock = elapsed + site.Offset - (eastWest ? 0 : 23);
        var lastFullGreenStart = 46 * Math.Floor((clock + 1e-8 - 18) / 46);
        return clock - lastFullGreenStart;
    }

    private int FaultPriority(int id)
    {
        var c = cars[id];
        if (repairs.Count >= 2 || id is Wrecker or Wagon || !WreckerAvailable || !Driving(c) ||
            c.Kind == "bicycle" || !CanRecover(c) || repairs.ContainsKey(id)) return 0;
        return 2;
    }

    private bool InspectionClear(Car c, Point door, Point forward)
    {
        for (var i = 0; i <= 6; i++)
        {
            var p = door + forward * (.31 * i);
            if (TownLayout.Obstacles.Any(b => p.X > b.MinX - .35 && p.X < b.MaxX + .35 &&
                p.Z > b.MinZ - .35 && p.Z < b.MaxZ + .35) ||
                NearbyCars(p, 6).Any(other => other != c && VehicleClearance(p, other) < .8) ||
                NearbyResidents(p, 2).Any(n => n.Position.Distance(p) < .8)) return false;
        }
        return true;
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
        if (!InspectionClear(c, door, hull.Forward)) return;
        var driver = neighbors[c.OwnerId];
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

    private bool ReservedForInspection(Car moving, in BodyHull hull)
    {
        if (inspections.Count == 0) return false;
        foreach (var stop in inspections.Values)
        {
            if (moving == stop.Car) continue;
            if (PointInsideVehicle(stop.Door, hull) || PointInsideVehicle(stop.Engine, hull) ||
                PointInsideVehicle((stop.Door + stop.Engine) * .5, hull)) return true;
        }
        return false;
    }

    private void MoveInspector(Neighbor n, Inspection stop, double dt)
    {
        var car = stop.Car;
        stop.Age += dt;
        n.Activity = "Roadside inspection";
        if (car.Broken && stop.Age < 1) return;
        var leaving = repairs.TryGetValue(car.Id, out var job) && stop.Age >= 10;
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
            ReleaseDriver(job!, n);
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
