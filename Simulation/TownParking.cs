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
    private sealed class ParkingBay(int id, int laneId, Point position, Point direction, double offset, bool service, int rackId = -1)
    {
        public int Id { get; } = id;
        public int LaneId { get; } = laneId;
        public Point Position { get; } = position;
        public Point Direction { get; } = direction;
        public double Offset { get; } = offset;
        public bool IsService { get; } = service;
        public int RackId { get; } = rackId;
        public bool IsBicycle => RackId >= 0;
        public Point LanePoint => Position - new Point(-Direction.Z, Direction.X) * (Offset - LaneOffset);
        private double Transition => IsBicycle ? 2.95 : BayTransition;
        public Point Approach => LanePoint - Direction * Transition;
        public Point Exit => LanePoint + Direction * (IsTowStand ? 3.6 : Transition);
        public bool IsTowStand { get; init; }
        public double Yaw => Math.Atan2(Direction.X, Direction.Z);
        public int CarId = -1;
    }

    // Spawn, reactivation, trips and diversions must agree on who can claim a
    // space. Fuel stops and the wrecker's return have their own reservations.
    private bool CanUseBay(Car car, ParkingBay bay) => !bay.IsService &&
        (car.Id == Wagon) == (bay.Id == policeBase) &&
        (car.Id == Wrecker) == (bay.Id == towBase) && bay.IsBicycle == (car.Kind == "bicycle");

    private void BuildParkingAndLanes()
    {
        foreach (var node in streets) foreach (var next in node.Edges)
        {
            var delta = streets[next].Position - node.Position;
            var lane = new Lane(lanes.Count, node.Id, next, delta.Normalized, delta.Length);
            lanes.Add(lane);
            // Keep both engine doors and the clear apron between them open.
            if (lane.From == 16 && lane.To == 30) continue;
            // Keep both side approaches clear for the drive-through workshop.
            // The wrecker has its own painted stand beside the fuel apron.
            if (lane.From == 14 && lane.To == 10)
            {
                towBase = parkingBays.Count;
                parkingBays.Add(new(towBase, lane.Id, new(24.4, 34.7), lane.Direction, 4.4, false) { IsTowStand = true });
                continue;
            }
            if (lane.From == 11 && lane.To == 15) continue;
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
            // Each parking curve must begin after the turn ends, 4.4 m from
            // the junction. The short links to the garden fit one midpoint
            // bay in each direction. Two would turn the route back on itself.
            const double turnClearance = 4.4 + BayTransition;
            if (lane.Length < 2 * turnClearance) continue;
            var count = lane.Length > 30 ? 5 : lane.Length >= 2 * turnClearance + 6.4 ? 2 : 1;
            var margin = count == 5 ? 8.3 : (lane.Length - 6.4) / 2;
            for (var i = 0; i < count; i++)
            {
                var along = count == 1 ? lane.Length / 2 : margin + i * (lane.Length - 2 * margin) / (count - 1);
                // A bay opening into a red-light queue cannot merge until
                // the last queued car has cleared both the lane and the turn.
                if (TownLayout.HasSignal(lane.To) && lane.Length - along < SignalQueueLength + BayTransition) continue;
                var basePoint = node.Position + lane.Direction * along;
                if (ReservedForRack(lane, basePoint)) continue;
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
                    if (!BayClear(bay) || parkingBays.Any(b => b.Position.Distance(bay.Position) < 14 &&
                        (BayConflict(b, bay) || BayConflict(bay, b)))) continue;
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
        // Append bike spaces last. ParkingBays on the wire is the truck-sized
        // curb layout. The smaller spaces travel with their shared rack.
        BuildBikeRacks();
    }

    private void WaitForManeuver(Car car)
    {
        car.Velocity = 0;
        car.Status = "Waiting for a clear parking maneuver";
        if (car.Id == Wagon || car.CurrentBay < 0 || car.TargetBay < 0 || car.Distance != 0 ||
            parkingBays[car.CurrentBay].IsService) return;

        // After two full signal cycles without a gap, a driver still parked
        // at the original curb can release the unused space and walk instead.
        // Give a homebound commuter one more cycle before leaving the car
        // downtown overnight. The car stays parked until a safe gap opens.
        if (car.AwaitingSince < 0) car.AwaitingSince = elapsed;
        var cycles = homes[car.OwnerId].Commute?.Phase == CommutePhase.Returning ? 3 : 2;
        if (elapsed - car.AwaitingSince < 46 * cycles) return;
        // A breakdown can block the very first pullout of a fuel trip. The
        // driver is still at the original curb, so release the unused pump
        // and the attendant as well as the reservation before walking.
        if (car.Id == serviceCar) EndService(intelligence!);
        parkingBays[car.TargetBay].CarId = -1;
        car.TargetBay = car.BlockedBy = -1;
        car.AwaitingSince = -1; car.StopTime = 0;
        car.Trip = false; car.Parking = true; car.StayUntil = elapsed + 1.2;
        car.Status = "Leaving the car parked to continue on foot";
    }

    // An incident on the final block can prevent admission for the entire
    // repair. A driver still at the stop line can choose a nearby block and
    // walk the last leg. Never change a reserved pump or interrupt a turn.
    private void TryAlternateParking(Car car)
    {
        if (car.CurrentBay >= 0 || car.TargetBay < 0 || car.Passed.Count != 0 ||
            car.ManeuverUntil > car.Distance || car.StopTime < 12 || car.Velocity > .05 ||
            elapsed < car.RetryAt) return;
        var target = parkingBays[car.TargetBay];
        var stop = UpcomingStop(car);
        if (stop == null || Math.Abs(stop.Distance - car.Distance - StopGap) > .3) return;
        var heading = new Point(Math.Sin(car.Yaw), Math.Cos(car.Yaw));
        var inbound = lanes.FirstOrDefault(l => l.To == stop.Node && l.Direction.Distance(heading) < .01);
        if (inbound is null) return;

        // A queue for an intermediate block can seal the wrecker into its
        // stand. Reuse the garage's legal detour while keeping the same bay.
        if (!ReferenceEquals(stop, car.Route.Stops[^1]))
        {
            if (repairs.Count == 0) return;
            var next = car.Route.Stops[car.Route.Stops.IndexOf(stop) + 1].Node;
            if (repairs.Values.Any(job => job.Stage <= Stage.Hitching &&
                    job.Lane.From == stop.Node && job.Lane.To == next) &&
                ServicePath(inbound, lanes[target.LaneId]) is { Length: > 1 } route)
                FollowLanes(car, route, target, null);
            return;
        }
        if (car.Id == Wagon) { DivertPoliceArrival(car, inbound, target, stop); return; }
        if (target.IsService) return;
        car.RetryAt = elapsed + 3;

        // Two long vehicles making their last turns can each block the other's
        // parking curve from opposite stop lines. One circles the block while
        // retaining its destination. The new turn still needs normal admission.
        if (car.StopTime >= 30 && NearbyCars(streets[stop.Node].Position, 12).Any(other =>
            other != car && other.Trip && !other.Broken && other.StopTime >= 8 && other.TargetBay >= 0 &&
            other.Route.Stops[^1].Node == stop.Node && ReferenceEquals(UpcomingStop(other), other.Route.Stops[^1]) &&
            other.ManeuverUntil <= other.Distance &&
            CorridorHits(car, car.Distance, car.Route.Length, other.Position, other.Yaw, other.Kind) &&
            CorridorHits(other, other.Distance, other.Route.Length, car.Position, car.Yaw, car.Kind)))
        {
            var alternate = laneSuccessors[inbound.Id].Where(next => next.Id != target.LaneId)
                .MinBy(next => next.Direction.Distance(heading));
            if (alternate is not null)
            {
                FollowLanes(car, [inbound.Id, .. FindLanePath(alternate.Id, target.LaneId)], target, null);
                return;
            }
        }
        // The queue behind a breakdown can obstruct a turn into a deep
        // pullout on the opposite curb. The driver waiting for that turn
        // may in turn block the tow truck from reaching the stalled motor.
        bool BlockedByRecovery(Car other)
        {
            if (other == car || other.Velocity >= .05 ||
                !CorridorHits(car, car.Distance, car.Route.Length, other.Position, other.Yaw, other.Kind)) return false;
            if (other.Broken) return true;
            if (!other.Trip || other.Parking) return false;
            foreach (var job in repairs.Values)
            {
                if (job.Stage > Stage.Hitching) continue;
                var gap = job.Motor.Position - other.Position;
                var dir = job.Lane.Direction;
                var along = gap.X * dir.X + gap.Z * dir.Z;
                if (along > 0 && along < job.Lane.Length &&
                    Math.Abs(gap.X * dir.Z - gap.Z * dir.X) < 1 &&
                    Math.Sin(other.Yaw) * dir.X + Math.Cos(other.Yaw) * dir.Z > .98) return true;
            }
            return false;
        }
        if (brokenVehicles.Count == 0 || !ActiveRoadUsers().Any(BlockedByRecovery)) return;
        // Keep the original destination within a single block of the new space.
        var destination = new Point(car.TripX, car.TripZ);
        foreach (var bay in parkingBays.Where(b => b.CarId < 0 && CanUseBay(car, b) && b.Position.Distance(destination) <= 40)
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

    // At corners, two recessed parking spaces can fit while their
    // curved pullouts still sweep over the other vehicle's bumper.
    private static bool BayConflict(ParkingBay bay, ParkingBay parked)
    {
        var path = new Route();
        path.Add(bay.Approach);
        AddParkingCurve(path, bay.Approach, bay.Position, bay.Direction, true);
        AddParkingCurve(path, bay.Position, bay.Exit, bay.Direction, false);
        var other = (parked.Position, parked.Position, parked.Yaw);
        foreach (var run in path.SweptRuns(0, path.Length))
            if (SweptBodiesOverlap(run, "delivery", other, "delivery") ||
                SweptBodiesOverlap(run, "delivery", other, "sedan") ||
                SweptBodiesOverlap(run, "sedan", other, "delivery") ||
                SweptBodiesOverlap(run, "sedan", other, "sedan")) return true;
        return false;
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

    private static void AddParkingCurve(Route path, Point from, Point to, Point direction, bool arriving, bool bicycle = false)
    {
        // A bicycle runs parallel to the rail before stopping so its front
        // wheel clears the steelwork and the next locked bicycle.
        var laneTangent = bicycle ? .35 : 3.35;
        var bayTangent = bicycle ? 1.8 : 1.0;
        var lead = arriving ? laneTangent : bayTangent;
        var tail = arriving ? bayTangent : laneTangent;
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
