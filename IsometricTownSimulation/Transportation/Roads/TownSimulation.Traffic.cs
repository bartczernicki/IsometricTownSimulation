using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Layouts;
using IsometricTownSimulation.Transportation.Vehicles;

namespace IsometricTownSimulation;

public sealed partial class TownSimulation
{
    private bool TripInProgress(int id)
    {
        if (id < 0 || id >= traffic) return false;
        var c = cars[id];
        return c.Trip && !c.Pending && c.OwnerId >= 0 && c.OwnerId < population &&
            (c.Occupants.Contains(c.OwnerId) && neighbors[c.OwnerId].VehicleId == id ||
             breakdowns.FindInspection(c.OwnerId)?.Car == c);
    }

    // Only count the straight road portion of an occupied trip. Leaving a
    // bay or waiting for the attendant is part of a stop, not a traffic queue.
    internal bool Driving(Car c) => TripInProgress(c.Id) && !c.Broken && !c.Parking && !c.AwaitingBay &&
        !c.Reversing && c.Boarding <= 0 && c.Id != serviceCar && !IsInspecting(c.OwnerId) &&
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
}
