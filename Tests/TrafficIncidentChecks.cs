using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Transportation.Parking;

namespace IsometricTownSimulation;

public sealed partial class TownSimulation
{
    internal void CheckTrafficIncidents()
    {
        static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
        var brain = Intelligence!;
        brain.Configure("eventFrequency", 0);
        var lane = Parking.Lanes.Single(l => l.To == 9 && l.From == 10);
        var queue = cars.Where(c => c.Id < traffic && !c.Pending && c.Kind == "sedan").Take(2)
            .Append(cars.First(c => c.Kind == "bicycle" && !c.Pending)).ToArray();
        Check(queue.Length == 3 && queue.All(c => Events.Breakdowns.FaultPriority(c.Id) == 0), "Parked motors cannot develop a spontaneous breakdown");
        for (var i = 0; i < queue.Length; i++)
        {
            var car = queue[i];
            car.Trip = true;
            car.Parking = false;
            car.CurrentBay = -1;
            car.ParkingStart = 50;
            car.Distance = 20;
            car.Position = streets[lane.To].Position - lane.Direction * (9 + 5 * i)
                + new Point(-lane.Direction.Z, lane.Direction.X) * ParkingManager.LaneOffset;
            car.Yaw = -Math.PI / 2;
            Check(Events.Breakdowns.FaultPriority(car.Id) == 0, "An empty car is ineligible even with a planned journey");
            car.Occupants.Add(car.OwnerId);
            neighbors[car.OwnerId].VehicleId = car.Id;
            Check(RoadTraffic.QueueApproach(car.Id).HasValue, "A real driver owns the stop");
            if (i == 0) Check(Events.Breakdowns.FaultPriority(car.Id) == 0, "A stop too close to the intersection leaves no hook-up space");
        }
        var middle = queue[1];
        Check(Events.Breakdowns.FaultPriority(middle.Id) == 0, "A short queue gap is not enough room to tow a car");
        middle.Boarding = 1;
        Check(RoadTraffic.QueueApproach(middle.Id) == null && Events.Breakdowns.FaultPriority(middle.Id) == 0, "Boarding is a routine stop");
        middle.Boarding = 0;
        middle.AwaitingBay = true;
        Check(RoadTraffic.QueueApproach(middle.Id) == null, "Bay wait is not congestion");
        middle.AwaitingBay = false;
        middle.ManeuverUntil = 25;
        Check(RoadTraffic.QueueApproach(middle.Id) == null, "Maneuver is not congestion");
        middle.ManeuverUntil = 0;
        Fuel.VehicleId = middle.Id;
        Check(RoadTraffic.QueueApproach(middle.Id) == null, "Service stops are excluded");
        Fuel.VehicleId = -1;
        void Step(double time)
        {
            var delta = time - elapsed;
            elapsed = time;
            Society.RebuildSpatialIndex();
            brain.Step(delta, time, 12, "clear", population,
                queue.Select(c => new AgentObservation(c.OwnerId, c.Position.X, c.Position.Z, true, false, false, c.Id, "driving")).ToArray(),
                queue.Select(c => new VehicleObservation(c.Id, c.OwnerId, c.Position.X, c.Position.Z, c.Velocity, true, false, c.Broken, c.Status, c.Yaw)).ToArray());
        }
        bool Congestion() => brain.Events.Any(e => !e.Resolved && e.Kind == "congestion");
        elapsed = 20;
        Step(30);
        Step(63.95);
        Check(!Congestion(), "The queue must get a complete green interval before any congestion report");
        Check(!Advance(0).Cars.Any(c => c.Frustrated), "Ordinary traffic lights should not trigger a gesture");
        Step(64);
        var held = Advance(0).Cars;
        Check(!held[queue[0].Id].Frustrated && held[middle.Id].Frustrated && held[queue[2].Id].Frustrated,
            "Only the blocked driver and cyclist should react after a missed green");
        middle.Boarding = 1;
        Check(!Advance(0).Cars[middle.Id].Frustrated, "Boarding must cancel an old wait immediately");
        middle.Boarding = 0;
        var moment = Moments.Capture().Single(m => m.Kind == "congestion");
        Check(moment.Car == middle.Id && moment.X == middle.Position.X && moment.Z == middle.Position.Z,
            "The queue camera follows the actual middle of the line");
        middle.Velocity = .6;
        Step(64.05);
        Check(!Advance(0).Cars[middle.Id].Frustrated, "Driving again ends the gesture");
        Check(!Congestion() && PauseForMoment(moment.Id) == null, "Vehicle motion retires both the queue and its live shortcut");
        // Move the same vehicles to an unsignalled approach.
        foreach (var car in queue) car.Position = car.Position + new Point(0, 23);
        middle.Velocity = 0;
        middle.Yaw = 0;
        Step(75);
        Check(!Congestion(), "Perpendicular traffic cannot form a queue");
        middle.Yaw = -Math.PI / 2;
        Step(82.95);
        Check(!Congestion(), "All three vehicles must be stationary for eight seconds");
        Step(83);
        Check(Congestion(), "Real unsignalled queue has no extra signal delay");
        Check(Advance(0).Cars[middle.Id].Frustrated, "The eight-second unsignalled wait also applies to the driver");
        brain.NotifyEvent("breakdown", "Motor stalled", middle.Position.X, middle.Position.Z, 240, middle.Id);
        brain.NotifyEvent("emergency", "Engine steaming", middle.Position.X, middle.Position.Z, 180, middle.Id);
        Configure("traffic", 0);
        Check(!Congestion() && !Moments.Capture().Any(m => m.Kind is "breakdown" or "emergency"),
            "Removing vehicles retires obsolete roadside stories even between ticks");
    }
}
