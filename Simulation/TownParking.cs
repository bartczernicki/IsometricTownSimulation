namespace Americana.Simulation;

public sealed partial class TownSimulation
{
    private readonly List<Lane> lanes = [];
    private Lane[][] laneSuccessors = [];
    private readonly List<ParkingBay> parkingBays = [];
    private readonly Dictionary<(int From, int To, int Epoch), int[]> lanePaths = [];
    private ParkingSite[] parkingSites = [], serviceSites = [];
    private const double LaneOffset = 1.65;
    private const double BayTransition = 3.85;
    // Leave space for the back of a delivery truck at the stop line.
    private const double SignalQueueLength = StopGap + 3;

    private sealed record Lane(int Id, int From, int To, Point Direction, double Length);
    private sealed class ParkingBay(int id, int laneId, Point position, Point direction, double offset, bool service)
    {
        public int Id { get; } = id;
        public int LaneId { get; } = laneId;
        public Point Position { get; } = position;
        public Point Direction { get; } = direction;
        public double Offset { get; } = offset;
        public bool IsService { get; } = service;
        public Point LanePoint => Position - new Point(-Direction.Z, Direction.X) * (Offset - LaneOffset);
        public Point Approach => LanePoint - Direction * BayTransition;
        public Point Exit => LanePoint + Direction * BayTransition;
        public double Yaw => Math.Atan2(Direction.X, Direction.Z);
        public int CarId = -1;
    }

    private void BuildParkingAndLanes()
    {
        foreach (var node in streets) foreach (var next in node.Edges)
        {
            var delta = streets[next].Position - node.Position;
            var lane = new Lane(lanes.Count, node.Id, next, delta.Normalized, delta.Length);
            lanes.Add(lane);
            if (lane.From == 15 && lane.To == 14)
            {
                foreach (var x in new[] { 29.8, 36.2 })
                    parkingBays.Add(new(parkingBays.Count, lane.Id, new Point(x, 37.6), lane.Direction, 5.4, true));
                continue;
            }
            // Prefer a recessed space beyond the through sidewalk. Use a shallower
            // roadside pullout where a deeper space would cross a building.
            // The four inward-facing rows meet at right angles. Keep a consistent
            // setback on these rows so a truck can turn out beside either neighbor.
            var centralSquare = lane.From is 5 or 6 or 9 or 10 && lane.To is 5 or 6 or 9 or 10;
            double[] offsets = centralSquare ? [4.4] : [6.6, 4.4];
            var count = delta.Length > 30 ? 5 : 2;
            var margin = delta.Length > 30 ? 8.3 : (delta.Length - 6.4) / 2;
            for (var i = 0; i < count; i++)
            {
                var along = margin + i * (delta.Length - 2 * margin) / (count - 1);
                // A bay opening into a red-light queue cannot merge until
                // the last queued car has cleared both the lane and the turn.
                if (lane.To is 9 or 10 && lane.Length - along < SignalQueueLength + BayTransition) continue;
                var basePoint = node.Position + lane.Direction * along;
                var yaw = Math.Atan2(lane.Direction.X, lane.Direction.Z);
                foreach (var offset in offsets)
                {
                    var position = basePoint + new Point(-lane.Direction.Z, lane.Direction.X) * offset;
                    // The waypoints beside a storefront, crossing or mailbox must stay
                    // reachable even when the longest vehicle occupies this space.
                    if (position.Z < -46 || walks.Any(w =>
                        w.Entrance && w.Position.Distance(position) < 3.3 ||
                        PointInsideVehicle(w.Position, position, yaw, "delivery") ||
                        PointInsideVehicle(w.Position, position, yaw, "sedan"))) continue;
                    if (PropCarPositions.Any(p => p.Distance(position) < 5.5)) continue;
                    var bay = new ParkingBay(parkingBays.Count, lane.Id, position, lane.Direction, offset, false);
                    if (parkingBays.Any(b => VehicleFootprintsOverlap(b.Position, b.Yaw, position, bay.Yaw, "delivery", "delivery"))) continue;
                    if (!BayClear(bay)) continue;
                    parkingBays.Add(bay);
                    break;
                }
            }
        }
        // Legal turns depend only on the fixed street layout. Keep insertion
        // order when building the adjacency lists so equal-cost routes enter
        // the priority queue in the same order as a full scan of the lanes.
        laneSuccessors = lanes.Select(lane => lanes.Where(next => next.From == lane.To && next.To != lane.From)
            .ToArray()).ToArray();
        parkingSites = parkingBays.Select(b => new ParkingSite(b.Id, b.Position.X, b.Position.Z, b.Yaw, b.IsService)).ToArray();
        serviceSites = parkingSites.Where(b => b.IsService).ToArray();
        if (parkingSites.Length - serviceSites.Length <= cars.Count)
            throw new InvalidOperationException($"Only {parkingSites.Length - serviceSites.Length} regular bays for {cars.Count} cars.");
    }

    private void WaitForManeuver(Car car)
    {
        car.Velocity = 0;
        car.Status = "Waiting for a clear parking maneuver";
        if (car.CurrentBay < 0 || car.TargetBay < 0 || car.Distance != 0 ||
            parkingBays[car.CurrentBay].IsService || parkingBays[car.TargetBay].IsService) return;

        // After two full signal cycles without a gap, a driver still parked
        // at the original curb can release the unused space and walk instead.
        if (car.AwaitingSince < 0) car.AwaitingSince = elapsed;
        if (elapsed - car.AwaitingSince < 92) return;
        parkingBays[car.TargetBay].CarId = -1;
        car.TargetBay = car.BlockedBy = -1;
        car.AwaitingSince = -1; car.StopTime = 0;
        car.Trip = false; car.Parking = true; car.StayUntil = elapsed + 1.2;
        car.Status = "Leaving the car parked to continue on foot";
    }

    // An incident on the final block can prevent admission for the entire
    // repair. A driver still at the stop line can choose a nearby block and
    // walk the last leg. Never divert a car already turning or going to a pump.
    private void TryAlternateParking(Car car)
    {
        if (car.CurrentBay >= 0 || car.TargetBay < 0 || car.Passed.Count != 0 ||
            car.ManeuverUntil > car.Distance || car.StopTime < 12 || car.Velocity > .05 ||
            elapsed < car.RetryAt) return;
        var target = parkingBays[car.TargetBay];
        var stop = car.Route.Stops[^1];
        if (target.IsService || Math.Abs(stop.Distance - car.Distance - StopGap) > .3) return;
        car.RetryAt = elapsed + 3;
        if (!brokenVehicles.Any(id => cars[id] is { Pending: false, Broken: true, Velocity: < .05 } stalled &&
            CorridorHits(car, car.Distance, car.Route.Length, stalled.Position, stalled.Yaw, stalled.Kind))) return;

        var heading = new Point(Math.Sin(car.Yaw), Math.Cos(car.Yaw));
        var inbound = lanes.FirstOrDefault(l => l.To == stop.Node && l.Direction.Distance(heading) < .01);
        if (inbound is null) return;
        // Keep the original destination within a single block of the new space.
        var destination = new Point(car.TripX, car.TripZ);
        foreach (var bay in parkingBays.Where(b => b.CarId < 0 && !b.IsService && b.Position.Distance(destination) <= 40)
            .OrderBy(b => b.Position.Distance(destination)))
        {
            var path = FindLanePath(inbound.Id, bay.LaneId);
            if (path.Count < 2 || path.Contains(target.LaneId)) continue;
            if (cars.Take(traffic).Any(c => c != car && !c.Pending &&
                VehicleFootprintsOverlap(bay.Position, bay.Yaw, c.Position, c.Yaw, car.Kind, c.Kind))) continue;
            target.CarId = -1;
            // Only the route changes. MoveCar still requires the signal,
            // crosswalk and exit to clear before admitting this turn.
            FollowLanes(car, path, bay, null);
            return;
        }
    }

    private bool TryPlanFuelStop(Car car, Point destination)
    {
        if (car.Kind == "bicycle") return false;
        var bay = parkingBays.Where(b => b.IsService && b.CarId < 0 &&
            cars.Take(traffic).Where(c => c != car && !c.Pending).All(c =>
                !VehicleFootprintsOverlap(b.Position, b.Yaw, c.Position, c.Yaw, car.Kind, c.Kind)))
            .MinBy(b => (b.Position.X < 33) == (car.Id % 2 == 0) ? 0 : 1);
        if (bay is null) return false;
        PlanTrip(car, destination, bay);
        return car.Trip;
    }

    private static bool BayClear(ParkingBay bay)
    {
        var path = new Route();
        path.Add(bay.Approach);
        AddParkingCurve(path, bay.Approach, bay.Position, bay.Direction, true);
        AddParkingCurve(path, bay.Position, bay.Exit, bay.Direction, false);
        // The truck has the longest rear overhang and the sedan the longest nose.
        foreach (var run in path.SweptRuns(0, path.Length))
            if (!ClearOfBuildings(run.A, run.B, run.Yaw, "delivery") ||
                !ClearOfBuildings(run.A, run.B, run.Yaw, "sedan")) return false;
        return true;
    }

    private static void AddParkingCurve(Route path, Point from, Point to, Point direction, bool arriving)
    {
        var lead = arriving ? 3.35 : 1.0;
        var tail = arriving ? 1.0 : 3.35;
        AddCurve(path, from, from + direction * lead, to - direction * tail, to);
    }

    // Separating axes of a translated oriented body and a ground-level rectangle.
    // The segment normal is needed for a reverse or diagonal movement.
    internal static bool ClearOfBuildings(Point start, Point end, double yaw, string kind)
    {
        var hull = VehicleHull(start, yaw, kind);
        var travel = (end - start) * .5;
        var center = hull.Center + travel;
        var halfX = Math.Abs(travel.X) + Math.Abs(hull.Forward.X) * hull.Length + Math.Abs(hull.Side.X) * hull.Width;
        var halfZ = Math.Abs(travel.Z) + Math.Abs(hull.Forward.Z) * hull.Length + Math.Abs(hull.Side.Z) * hull.Width;
        foreach (var wall in TownLayout.Obstacles)
        {
            if (center.X + halfX < wall.MinX - .05 || center.X - halfX > wall.MaxX + .05 ||
                center.Z + halfZ < wall.MinZ - .05 || center.Z - halfZ > wall.MaxZ + .05) continue;
            var delta = center - new Point((wall.MinX + wall.MaxX) * .5, (wall.MinZ + wall.MaxZ) * .5);
            bool Separated(Point axis)
            {
                static double Dot(Point a, Point b) => a.X * b.X + a.Z * b.Z;
                var radius = Math.Abs(Dot(travel, axis)) + Math.Abs(Dot(hull.Forward, axis)) * hull.Length +
                    Math.Abs(Dot(hull.Side, axis)) * hull.Width + Math.Abs(axis.X) * (wall.MaxX - wall.MinX) * .5 +
                    Math.Abs(axis.Z) * (wall.MaxZ - wall.MinZ) * .5;
                return Math.Abs(Dot(delta, axis)) >= radius + .05;
            }
            if (!Separated(hull.Side) && !Separated(hull.Forward) && !Separated(new Point(-travel.Z, travel.X).Normalized)) return false;
        }
        return true;
    }

    private double LaneDistance(Lane lane, Point point)
    {
        var offset = point - streets[lane.From].Position;
        var t = Math.Clamp(offset.X * lane.Direction.X + offset.Z * lane.Direction.Z, 0, lane.Length);
        return point.Distance(streets[lane.From].Position + lane.Direction * t);
    }

    /// <summary>A* over directed lanes; connections encode legal junction turns and no reversing.</summary>
    private IReadOnlyList<int> FindLanePath(int start, int goal)
    {
        var epoch = (int)(elapsed / 30);
        var key = (start, goal, epoch);
        if (lanePaths.TryGetValue(key, out var cache)) return cache;
        // A return to the same lane must make a circuit. Choose the first
        // legal turn before starting A* to avoid a search with no exit test.
        if (start == goal)
            return [start, .. FindLanePath(laneSuccessors[start][0].Id, goal)];

        // Cars stay still during a single search. Count each candidate lane's
        // queue once, then discard those counts. Another cache miss in the same
        // 30-second route epoch must still see current traffic.
        Span<int> congestionByLane = stackalloc int[lanes.Count];
        congestionByLane.Fill(-1);
        var frontier = new PriorityQueue<int, double>(); frontier.Enqueue(start, 0);
        var from = new Dictionary<int, int>(); var costs = new Dictionary<int, double> { [start] = 0 };
        while (frontier.TryDequeue(out var current, out _))
        {
            if (current == goal) break;
            var lane = lanes[current];
            foreach (var next in laneSuccessors[current])
            {
                ref var congestion = ref congestionByLane[next.Id];
                if (congestion < 0)
                {
                    congestion = 0;
                    for (var id = 0; id < traffic; id++)
                    {
                        var c = cars[id];
                        if (!c.Pending && !c.Parking && c.Velocity < .2 && LaneDistance(next, c.Position) < 2) congestion++;
                    }
                }
                var turn = 1 - (lane.Direction.X * next.Direction.X + lane.Direction.Z * next.Direction.Z);
                var cost = costs[current] + next.Length + turn * 2 + congestion * 6;
                if (costs.TryGetValue(next.Id, out var known) && cost >= known) continue;
                costs[next.Id] = cost; from[next.Id] = current;
                frontier.Enqueue(next.Id, cost + streets[next.To].Position.Distance(streets[lanes[goal].To].Position));
            }
        }
        if (!costs.ContainsKey(goal)) throw new InvalidOperationException("The directed lane graph has no legal route.");
        var path = new List<int> { goal };
        while (path[^1] != start) path.Add(from[path[^1]]);
        path.Reverse();
        if (lanePaths.Count > 2048) lanePaths.Clear();
        return lanePaths[key] = path.ToArray();
    }
}
