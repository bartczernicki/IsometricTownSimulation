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
    /// <summary>Checks whether a live trip is still associated with its owner, including a roadside inspection.</summary>
    /// <param name="id">The resident fleet vehicle ID to check.</param>
    /// <returns><see langword="true"/> for an active trip whose owner is aboard or inspecting the vehicle.</returns>
    internal bool TripInProgress(int id)
    {
        if (id < 0 || id >= town.Traffic) return false;
        var c = town.Cars[id];
        return c.Trip && !c.Pending && c.OwnerId >= 0 && c.OwnerId < town.Population &&
            (c.Occupants.Contains(c.OwnerId) && town.Residents[c.OwnerId].VehicleId == id ||
             town.Events.Breakdowns.FindInspection(c.OwnerId)?.Car == c);
    }

    /// <summary>
    /// Selects the driving portion of an occupied trip for queue detection, excluding parking,
    /// fuel service, and breakdown maneuvers.
    /// </summary>
    /// <param name="c">The resident vehicle to classify.</param>
    /// <returns><see langword="true"/> while the vehicle is on the road outside parking, service and breakdown maneuvers.</returns>
    internal bool Driving(Car c) => TripInProgress(c.Id) && !c.Broken && !c.Parking && !c.AwaitingBay &&
        !c.Reversing && c.Boarding <= 0 && c.Id != town.Fuel.VehicleId && !town.Events.IsInspecting(c.OwnerId) &&
        c.ManeuverUntil <= c.Distance && c.Distance >= c.DepartureEnd && c.Distance < c.ParkingStart;

    /// <summary>
    /// Matches the vehicle's position and heading to a lane away from the junctions
    /// and computes how long it must wait to qualify for a queue report.
    /// </summary>
    /// <param name="id">The resident fleet vehicle ID to locate.</param>
    /// <returns>The lane, longitudinal and lateral offsets and wait threshold in seconds, or <see langword="null"/> if ineligible.</returns>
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

    /// <summary>
    /// Checks for a stopped vehicle ahead or a blocked turn after movement.
    /// A pedestrian crossing or red light alone does not count as a traffic blockage.
    /// </summary>
    /// <param name="car">The resident vehicle whose delay is being classified.</param>
    /// <returns><see langword="true"/> when the driver is nearly stationary and another road user or maneuver blocks progress.</returns>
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

    /// <summary>Finds the wait needed to span the most recently completed green for this approach.</summary>
    /// <param name="elapsed">Elapsed simulation seconds at the time of the check.</param>
    /// <param name="node">The ID of a signalized junction.</param>
    /// <param name="eastWest"><see langword="true"/> for east-west traffic or <see langword="false"/> for north-south traffic.</param>
    /// <returns>Simulation seconds since the start of the last fully elapsed green interval.</returns>
    private static double GreenOpportunity(double elapsed, int node, bool eastWest)
    {
        var site = TownLayout.SignalAt(node);
        var clock = elapsed + site.Offset - (eastWest ? 0 : 23);
        var lastFullGreenStart = 46 * Math.Floor((clock + 1e-8 - 18) / 46);
        return clock - lastFullGreenStart;
    }
}
