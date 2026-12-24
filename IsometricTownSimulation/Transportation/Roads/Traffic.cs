using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Layouts;
using IsometricTownSimulation.Transportation.Parking;
using IsometricTownSimulation.Transportation.Vehicles;

namespace IsometricTownSimulation.Transportation.Roads;

/// <summary>
/// Tracks active journeys and checks how queues and traffic signals affect approaching vehicles.
/// </summary>
internal sealed class Traffic(TownSimulation town)
{
    internal bool TripInProgress(int id)
    {
        if (id < 0 || id >= town.Traffic) return false;
        var c = town.Cars[id];
        return c.Trip && !c.Pending && c.OwnerId >= 0 && c.OwnerId < town.Population &&
            (c.Occupants.Contains(c.OwnerId) && town.Residents[c.OwnerId].VehicleId == id ||
             town.Events.Breakdowns.FindInspection(c.OwnerId)?.Car == c);
    }

    // Only count the straight road portion of an occupied trip. Leaving a
    // bay or waiting for the attendant is part of a stop, not a traffic queue.
    internal bool Driving(Car c) => TripInProgress(c.Id) && !c.Broken && !c.Parking && !c.AwaitingBay &&
        !c.Reversing && c.Boarding <= 0 && c.Id != town.Fuel.VehicleId && !town.Events.IsInspecting(c.OwnerId) &&
        c.ManeuverUntil <= c.Distance && c.Distance >= c.DepartureEnd && c.Distance < c.ParkingStart;

    internal Intelligence.IntelligenceWorld.Approach? QueueApproach(int id)
    {
        var car = town.Cars[id];
        if (!Driving(car)) return null;
        var forward = new Point(Math.Sin(car.Yaw), Math.Cos(car.Yaw));
        foreach (var lane in town.Parking.Lanes)
        {
            var direction = lane.Direction;
            if (forward.X * direction.X + forward.Z * direction.Z < .98) continue;
            var offset = car.Position - town.Streets[lane.From].Position;
            var along = offset.X * direction.X + offset.Z * direction.Z;
            var across = offset.Z * direction.X - offset.X * direction.Z;
            if (along < 4.4 || along > lane.Length - 4.4 || Math.Abs(across - ParkingManager.LaneOffset) > .65) continue;
            // Each car must have waited through a full green. A partial green
            // at arrival, amber or all-red alone cannot trigger a bulletin.
            var wait = TownLayout.HasSignal(lane.To)
                ? GreenOpportunity(town.Elapsed, lane.To, direction.X != 0) : 8;
            return new(lane.Id, along, across, wait);
        }
        return null;
    }

    // Check the current physical cause after movement. A crossing or a long
    // red light alone should never make a driver shake a fist.
    internal bool BlockedInTraffic(Car car)
    {
        if (car.Velocity >= .2 || !Driving(car)) return false;
        var forward = new Point(Math.Sin(car.Yaw), Math.Cos(car.Yaw));
        foreach (var other in town.Society.NearbyCars(car.Position, 6))
        {
            if (other == car || other.Parking || other.Velocity >= .2) continue;
            var offset = other.Position - car.Position;
            var ahead = offset.X * forward.X + offset.Z * forward.Z;
            var lateral = Math.Abs(offset.X * forward.Z - offset.Z * forward.X);
            if (ahead is > 0 and < 6 && lateral < 1.6 && Math.Cos(other.Yaw - car.Yaw) > .5) return true;
        }
        return TownSimulation.UpcomingStop(car) is { } stop && !car.Passed.Contains(stop.Node) &&
            stop.Distance - car.Distance < TownSimulation.StopGap + .3 &&
            (!town.HasExitRoom(car, stop) || town.Maneuvers.JunctionBlocked(car, stop) ||
             town.Maneuvers.ManeuverBlocksJunction(car, stop));
    }

    private static double GreenOpportunity(double elapsed, int node, bool eastWest)
    {
        var site = TownLayout.SignalAt(node);
        var clock = elapsed + site.Offset - (eastWest ? 0 : 23);
        var lastFullGreenStart = 46 * Math.Floor((clock + 1e-8 - 18) / 46);
        return clock - lastFullGreenStart;
    }
}
