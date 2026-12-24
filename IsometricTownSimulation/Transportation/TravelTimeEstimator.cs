using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Residents;

namespace IsometricTownSimulation.Transportation;

/// <summary>
/// Estimates travel in simulation seconds (one town minute per second on the moving clock).
/// Candidate checks use distance only. Committed walks use the same route as the pedestrian.
/// </summary>
internal sealed class TravelTimeEstimator(TownSimulation town)
{
    internal const double ArrivalBuffer = 5;
    internal bool ClockAdvances => town.DayCycle;

    internal double Estimate(int id, double distance, int? vehicleId)
    {
        var n = town.Resident(id);
        if (distance > 35 && vehicleId is int v && v < town.Traffic && v >= 0 &&
            town.Cars[v] is { Pending: false, Broken: false } car && car.OwnerId == id)
            return 12 + distance * 1.25 / Math.Max(1, car.Cruise);
        // Straight-line distance misses the turns of the rectangular sidewalk grid.
        // Approximate its length until there is an actual route to measure.
        return distance * 1.25 / n.Pace;
    }

    internal double Walk(Point from, Point to, double pace)
    {
        if (from.Distance(to) < 1.25) return from.Distance(to) / pace;
        var start = town.WalkDetours.NearestWalkNode(from);
        var goal = town.WalkDetours.NearestWalkNode(to);
        var path = town.FindWalkPath(start, goal);
        return RouteTime(from, path.AsSpan(town.Bicycles.OnFirstSidewalk(from, path) ? 1 : 0), to, pace);
    }

    internal double Homeward(Resident n, int door) =>
        RouteTime(n.Position, town.FindWalkPath(n.Node, door), town.WalkPosition(door), n.BriskPace);

    private double RouteTime(Point from, ReadOnlySpan<int> path, Point to, double pace)
    {
        var distance = 0d;
        foreach (var node in path)
        {
            var at = town.WalkPosition(node);
            distance += from.Distance(at);
            from = at;
        }
        return (distance + from.Distance(to)) / pace;
    }

    internal double Remaining(int id, AgentIntent intent)
    {
        var n = town.Resident(id);
        var end = new Point(intent.DestinationX, intent.DestinationZ);
        if (intent.WantsVehicle && intent.VehicleId is int v && v >= 0 && v < town.Cars.Count)
        {
            var car = town.Cars[v];
            var onboard = n.VehicleId == v;
            var boarding = onboard ? 0 : Walk(n.Position, car.Position, n.Pace) + 2;
            var road = onboard && car.Trip ? Math.Max(0, car.Route.Length - car.Distance) :
                car.Position.Distance(end) * 1.25;
            // Allow time for parking and the last walk from the curb.
            return boarding + road / Math.Max(1, car.Cruise) + 6;
        }
        if (n.CachedGoalDestination == end && n.GoalNode == n.CachedGoalNode)
            return RouteTime(n.Position, n.Path.AsSpan(), end, n.WalkingPace);
        return Walk(n.Position, end, n.WalkingPace);
    }

    internal bool Waiting(int id)
    {
        var n = town.Resident(id);
        return n.Crossing || n.WaitingCrossing >= 0 || n.VisitStage is "entering" or "exiting" ||
            n.VehicleId is int v && town.Cars[v] is { Broken: false } car &&
                (car.AwaitingBay || car.BlockedBy >= 0 || car.StopTime > 0);
    }
}
