using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Layouts;
using IsometricTownSimulation.Residents;
using IsometricTownSimulation.Services.Police;
using IsometricTownSimulation.Transportation.Commuting;
using IsometricTownSimulation.Transportation.Recovery;
using IsometricTownSimulation.Transportation.Roads;
using IsometricTownSimulation.Transportation.Vehicles;
using static IsometricTownSimulation.TownSimulation;

namespace IsometricTownSimulation.Transportation.Parking;

/// <summary>
/// Builds lanes and parking bays, plans routes between them, and manages arrivals and departures.
/// </summary>
internal sealed class ParkingManager(TownSimulation town)
{
    private readonly List<Lane> lanes = [];
    private Lane[][] laneSuccessors = [];
    private readonly List<ParkingBay> parkingBays = [];
    private readonly Dictionary<(int From, int To, int Epoch), int[]> lanePaths = [];
    private ParkingSite[] parkingSites = [], serviceSites = [];
    internal const double LaneOffset = 1.65;
    internal const double BayTransition = 3.85;
    // Leave space for the back of a delivery truck at the stop line.
    private const double SignalQueueLength = StopGap + 3;

    internal IReadOnlyList<Lane> Lanes => lanes;
    internal IReadOnlyList<IReadOnlyList<Lane>> LaneSuccessors => laneSuccessors;
    internal IReadOnlyList<ParkingBay> Bays => parkingBays;
    internal int TowBase { get; private set; } = -1;
    internal ParkingSite[] Sites => parkingSites;
    internal ParkingSite[] ServiceSites => serviceSites;

    internal void AddBicycleBay(ParkingBay bay) => parkingBays.Add(bay);
    internal void ClearLanePaths() => lanePaths.Clear();

    /// <summary>
    /// Checks vehicle and bay compatibility before testing occupancy or clearance.
    /// The fuel pump and the wrecker’s return space have separate reservation rules.
    /// </summary>
    /// <param name="car">The vehicle seeking a regular parking space.</param>
    /// <param name="bay">The bay to check for service, fleet and bicycle restrictions.</param>
    /// <returns><see langword="true"/> if the vehicle is allowed to claim this bay for normal parking.</returns>
    internal bool CanUseBay(Car car, ParkingBay bay) => !bay.IsService &&
        (car.Id == PoliceDispatch.Wagon) == (bay.Id == town.Police.BaseBay) &&
        (car.Id == VehicleRecovery.Wrecker) == (bay.Id == TowBase) && bay.IsBicycle == (car.Kind == "bicycle");

    /// <summary>
    /// Checks physical clearance against the active resident fleet when planning a trip.
    /// Callers handle bay eligibility and reservations separately.
    /// </summary>
    /// <param name="car">The vehicle seeking a space, excluded from the check.</param>
    /// <param name="bay">The proposed parking position and heading.</param>
    /// <param name="placedCount">During setup only the first vehicles have real parking positions.</param>
    /// <returns>True if another vehicle overlaps the proposed footprint or violates its clearance margin.</returns>
    internal bool BlockedByAnotherVehicle(Car car, ParkingBay bay, int? placedCount = null)
    {
        var count = placedCount ?? town.Traffic;
        for (var id = 0; id < count; id++)
        {
            var other = town.Cars[id];
            if (other == car || other.Pending) continue;
            if (Society.VehicleFootprintsOverlap(bay.Position, bay.Yaw, other.Position, other.Yaw, car.Kind, other.Kind))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Builds directed lanes and legal turns from the street network, fits parking bays
    /// around obstacles and walking routes, then adds the bicycle racks.
    /// </summary>
    /// <exception cref="InvalidOperationException">The number of non-service bays does not exceed the size of the vehicle fleet.</exception>
    internal void BuildParkingAndLanes()
    {
        // Keep each accepted bay's entry and exit curves only while fitting
        // the layout. Later bays must check both directions of a conflict.
        var accessPaths = new List<Route>();
        void AddBay(ParkingBay bay, Route? path = null)
        {
            parkingBays.Add(bay);
            accessPaths.Add(path ?? BayAccessPath(bay));
        }

        foreach (var node in town.Streets) foreach (var next in node.Edges)
        {
            var delta = town.Streets[next].Position - node.Position;
            var lane = new Lane(lanes.Count, node.Id, next, delta.Normalized, delta.Length);
            lanes.Add(lane);
            // Keep both engine doors and the clear apron between them open.
            if (lane.From == 16 && lane.To == 30) continue;
            // Keep both side approaches clear for the drive-through workshop.
            // The wrecker has its own painted stand beside the fuel apron.
            if (lane.From == 14 && lane.To == 10)
            {
                TowBase = parkingBays.Count;
                AddBay(new(TowBase, lane.Id, new(24.4, 34.7), lane.Direction, 4.4, false) { IsTowStand = true });
                continue;
            }
            if (lane.From == 11 && lane.To == 15) continue;
            if (lane.From == 15 && lane.To == 14)
            {
                foreach (var x in new[] { 29.8, 36.2 })
                    AddBay(new(parkingBays.Count, lane.Id, new Point(x, 37.6), lane.Direction, 5.4, true));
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
                if (town.Bicycles.ReservedForRack(lane, basePoint)) continue;
                var yaw = Math.Atan2(lane.Direction.X, lane.Direction.Z);
                foreach (var offset in offsets)
                {
                    var position = basePoint + new Point(-lane.Direction.Z, lane.Direction.X) * offset;
                    // The waypoints beside a storefront, crossing or mailbox must stay
                    // reachable even when the longest vehicle occupies this space.
                    if (position.Z < -46 || town.Walks.Any(w =>
                        w.Entrance && w.Position.Distance(position) < 3.3 ||
                        Society.PointInsideVehicle(w.Position, position, yaw, "delivery") ||
                        Society.PointInsideVehicle(w.Position, position, yaw, "sedan"))) continue;
                    if (SceneGeometry.DistanceToParkedScenery(position) < 5.5) continue;
                    var bay = new ParkingBay(parkingBays.Count, lane.Id, position, lane.Direction, offset, false);
                    if (parkingBays.Any(b => Society.VehicleFootprintsOverlap(b.Position, b.Yaw, position, bay.Yaw, "delivery", "delivery"))) continue;
                    var path = BayAccessPath(bay);
                    if (!BayClear(path) || parkingBays.Any(b => b.Position.Distance(bay.Position) < 14 &&
                        (BayConflict(accessPaths[b.Id], bay) || BayConflict(path, b)))) continue;
                    AddBay(bay, path);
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
        if (parkingSites.Length - serviceSites.Length <= town.Cars.Count)
            throw new InvalidOperationException($"Only {parkingSites.Length - serviceSites.Length} regular bays for {town.Cars.Count} cars.");
        // Append bike spaces last. ParkingBays on the wire is the truck-sized
        // curb layout. The smaller spaces travel with their shared rack.
        town.Bicycles.BuildBikeRacks();
    }

    /// <summary>
    /// Stops a blocked vehicle and times its wait to pull out. If the driver can
    /// continue on foot after a prolonged wait, releases the unused destination bay.
    /// </summary>
    /// <param name="car">The vehicle waiting for clearance to maneuver.</param>
    internal void WaitForManeuver(Car car)
    {
        car.Velocity = 0;
        car.Status = "Waiting for a clear parking maneuver";
        if (car.Id == PoliceDispatch.Wagon || car.CurrentBay < 0 || car.TargetBay < 0 || car.Distance != 0 ||
            parkingBays[car.CurrentBay].IsService) return;

        // After two full signal cycles without a gap, a driver still parked
        // at the original curb can release the unused space and walk instead.
        // Give a homebound commuter one more cycle before leaving the car
        // downtown overnight. The car stays parked until a safe gap opens.
        if (car.AwaitingSince < 0) car.AwaitingSince = town.Elapsed;
        var cycles = town.Homes.Households[car.OwnerId].Commute?.Phase == CommutePhase.Returning ? 3 : 2;
        if (town.Elapsed - car.AwaitingSince < 46 * cycles) return;
        // A breakdown can block the very first pullout of a fuel trip. The
        // driver is still at the original curb, so release the unused pump
        // and the attendant as well as the reservation before walking.
        if (car.Id == town.Fuel.VehicleId) town.Fuel.EndService(town.Brain);
        parkingBays[car.TargetBay].CarId = -1;
        car.TargetBay = car.BlockedBy = -1;
        car.AwaitingSince = -1; car.StopTime = 0;
        car.Trip = false; car.Parking = true; car.StayUntil = town.Elapsed + 1.2;
        car.Status = "Leaving the car parked to continue on foot";
    }

    /// <summary>
    /// Reroutes a driver waiting at a stop line, keeping the reserved bay when possible or finding
    /// another block for the final walk. Leaves fuel reservations and turns in progress intact.
    /// </summary>
    /// <param name="car">The stopped vehicle whose route and bay reservation may change.</param>
    internal void TryAlternateParking(Car car)
    {
        if (car.CurrentBay >= 0 || car.TargetBay < 0 || car.Passed.Count != 0 ||
            car.ManeuverUntil > car.Distance || car.StopTime < 12 || car.Velocity > .05 ||
            town.Elapsed < car.RetryAt) return;
        var target = parkingBays[car.TargetBay];
        var stop = UpcomingStop(car);
        if (stop == null || Math.Abs(stop.Distance - car.Distance - StopGap) > .3) return;
        var heading = Point.FromYaw(car.Yaw);
        var inbound = lanes.FirstOrDefault(l => l.To == stop.Node && l.Direction.Distance(heading) < .01);
        if (inbound is null) return;

        // A driver between the two engines can be waiting for the lead to
        // leave, while the lead cannot leave until the ladder arrives. Take
        // another legal turn from the stop line and keep the original bay.
        var fire = town.Events.Incidents.Fire;
        if (fire.Current is { WaterAt: < 0 } && fire.Engines[0] is { Status: "On scene" } lead &&
            fire.Engines[1] is { Trip: true } ladder && !town.HasExitRoom(car, stop) &&
            Maneuvers.CorridorHits(car, car.Distance, Maneuvers.JunctionEnd(car, stop), lead.Position, lead.Yaw, lead.Kind) &&
            Maneuvers.CorridorHits(ladder, ladder.Distance, ladder.Route.Length, car.Position, car.Yaw, car.Kind))
        {
            var index = car.Route.Stops.IndexOf(stop);
            var blocked = index + 1 < car.Route.Stops.Count ? car.Route.Stops[index + 1].Node : lanes[target.LaneId].To;
            var detour = laneSuccessors[inbound.Id].Where(l => l.To != blocked)
                .Select(l => FindLanePath(l.Id, target.LaneId)).MinBy(path => path.Count);
            if (detour != null)
            {
                town.Society.FollowLanes(car, [inbound.Id, .. detour], target, null);
                return;
            }
        }

        // A queue for an intermediate block can seal the wrecker into its
        // stand. Reuse the garage's legal detour while keeping the same bay.
        if (!ReferenceEquals(stop, car.Route.Stops[^1]))
        {
            if (town.Recovery.Repairs.Count == 0) return;
            var next = car.Route.Stops[car.Route.Stops.IndexOf(stop) + 1].Node;
            if (town.Recovery.Repairs.Values.Any(job => job.BlocksTraffic &&
                    job.Lane.From == stop.Node && job.Lane.To == next) &&
                town.Recovery.ServicePath(inbound, lanes[target.LaneId]) is { Length: > 1 } route)
                town.Society.FollowLanes(car, route, target, null);
            return;
        }
        if (car.Id == PoliceDispatch.Wagon) { town.Police.DivertPoliceArrival(car, inbound, target, stop); return; }
        if (target.IsService) return;
        car.RetryAt = town.Elapsed + 3;

        // Two long vehicles making their last turns can each block the other's
        // parking curve from opposite stop lines. One circles the block while
        // retaining its destination. The new turn still needs normal admission.
        if (car.StopTime >= 30 && town.Society.NearbyCars(town.Streets[stop.Node].Position, 12).Any(other =>
            other != car && other.Trip && !other.Broken && other.StopTime >= 8 && other.TargetBay >= 0 &&
            other.Route.Stops[^1].Node == stop.Node && ReferenceEquals(UpcomingStop(other), other.Route.Stops[^1]) &&
            other.ManeuverUntil <= other.Distance &&
            Maneuvers.CorridorHits(car, car.Distance, car.Route.Length, other.Position, other.Yaw, other.Kind) &&
            Maneuvers.CorridorHits(other, other.Distance, other.Route.Length, car.Position, car.Yaw, car.Kind)))
        {
            var alternate = laneSuccessors[inbound.Id].Where(next => next.Id != target.LaneId)
                .MinBy(next => next.Direction.Distance(heading));
            if (alternate is not null)
            {
                town.Society.FollowLanes(car, [inbound.Id, .. FindLanePath(alternate.Id, target.LaneId)], target, null);
                return;
            }
        }
        // The queue behind a breakdown can obstruct a turn into a deep
        // pullout on the opposite curb. The driver waiting for that turn
        // may in turn block the tow truck from reaching the stalled motor.
        bool BlockedByRecovery(Car other)
        {
            if (other == car || other.Velocity >= .05 ||
                !Maneuvers.CorridorHits(car, car.Distance, car.Route.Length, other.Position, other.Yaw, other.Kind)) return false;
            if (other.Broken) return true;
            if (!other.Trip || other.Parking) return false;
            foreach (var job in town.Recovery.Repairs.Values)
            {
                if (!job.BlocksTraffic) continue;
                var gap = job.Motor.Position - other.Position;
                var dir = job.Lane.Direction;
                var along = gap.Dot(dir);
                if (along > 0 && along < job.Lane.Length &&
                    Math.Abs(gap.Cross(dir)) < 1 &&
                    Point.FromYaw(other.Yaw).Dot(dir) > .98) return true;
            }
            return false;
        }
        var breakdown = town.Events.Breakdowns.HasBreakdowns && town.Visitors.ActiveRoadUsers().Any(BlockedByRecovery);
        // A queue can also reach the rack from the next block, e.g. while
        // an engine is on scene. A long red or a busy crosswalk alone is
        // never a reason to change racks. Require a blocked final turn.
        if (!breakdown && (!target.IsBicycle || car.StopTime < 30 || town.HasExitRoom(car, stop))) return;
        // Keep the original destination within a single block of the new space.
        var destination = new Point(car.TripX, car.TripZ);
        var goal = target.IsBicycle ? town.WalkDetours.NearestWalkNode(destination) : -1;
        var maxWalk = breakdown ? double.PositiveInfinity : town.Bicycles.WalkDistance(target, destination, goal);
        var candidates = parkingBays.Where(b => b.CarId < 0 && CanUseBay(car, b) && b.Position.Distance(destination) <= 40)
            .Select(b => (Bay: b, Walk: b.IsBicycle ? town.Bicycles.WalkDistance(b, destination, goal) : b.Position.Distance(destination)))
            .Where(option => option.Walk < maxWalk).OrderBy(option => option.Walk);
        foreach (var (bay, _) in candidates)
        {
            // Several racks can share a shortest route through the very same
            // stalled motor. Search legal turns with that lane closed instead.
            var path = bay.IsBicycle ? town.Recovery.ServicePath(inbound, lanes[bay.LaneId], blockedLane: target.LaneId) :
                FindLanePath(inbound.Id, bay.LaneId);
            if (path is not { Count: >= 2 } || path.Contains(target.LaneId)) continue;
            if (BlockedByAnotherVehicle(car, bay)) continue;
            target.CarId = -1;
            // Only the route changes. MoveCar still requires the signal,
            // crosswalk and exit to clear before admitting this turn.
            town.Society.FollowLanes(car, path, bay, null);
            return;
        }
    }

    /// <summary>Selects a free pump clear of nearby vehicles and tries to route the driver to it.</summary>
    /// <param name="car">The vehicle requesting fuel. Bicycles are ineligible.</param>
    /// <param name="destination">The original trip destination to retain for the onward journey.</param>
    /// <returns><see langword="true"/> if the vehicle started a trip to a fuel bay.</returns>
    internal bool TryPlanFuelStop(Car car, Point destination)
    {
        if (car.Kind == "bicycle") return false;
        var bay = parkingBays.Where(b => b.IsService && b.CarId < 0 && !BlockedByAnotherVehicle(car, b))
            .MinBy(b => (b.Position.X < 33) == (car.Id % 2 == 0) ? 0 : 1);
        if (bay is null) return false;
        town.Society.PlanTrip(car, destination, bay);
        return car.Trip;
    }

    /// <summary>Builds the full parking maneuver used for both building and neighboring bay clearance.</summary>
    private static Route BayAccessPath(ParkingBay bay)
    {
        var path = new Route();
        path.Add(bay.Approach);
        AddParkingCurve(path, bay.Approach, bay.Position, bay.Direction, true);
        AddParkingCurve(path, bay.Position, bay.Exit, bay.Direction, false);
        return path;
    }

    /// <summary>
    /// Checks whether entering or leaving one bay would clip a vehicle in another, even when both
    /// parked vehicles fit. Tests both sedan and truck footprints.
    /// </summary>
    /// <param name="path">The entry and exit curves of the moving vehicle.</param>
    /// <param name="parked">The bay occupied by the stationary vehicle.</param>
    /// <returns><see langword="true"/> if any tested pairing conflicts during entry or exit.</returns>
    private static bool BayConflict(Route path, ParkingBay parked)
    {
        var other = (parked.Position, parked.Position, parked.Yaw);
        foreach (var run in path.SweptRuns(0, path.Length))
            if (Maneuvers.SweptBodiesOverlap(run, "delivery", other, "delivery") ||
                Maneuvers.SweptBodiesOverlap(run, "delivery", other, "sedan") ||
                Maneuvers.SweptBodiesOverlap(run, "sedan", other, "delivery") ||
                Maneuvers.SweptBodiesOverlap(run, "sedan", other, "sedan")) return true;
        return false;
    }

    /// <summary>Tests both approach and departure curves for clearance from ground-level obstacles.</summary>
    /// <param name="path">The entry and exit curves of the proposed space.</param>
    /// <returns><see langword="true"/> if both a delivery truck and a sedan can enter and leave safely.</returns>
    private static bool BayClear(Route path)
    {
        // The truck has the longest rear overhang and the sedan the longest nose.
        foreach (var run in path.SweptRuns(0, path.Length))
            if (!ClearOfBuildings(run.A, run.B, run.Yaw, "delivery") ||
                !ClearOfBuildings(run.A, run.B, run.Yaw, "sedan")) return false;
        return true;
    }

    /// <summary>Appends a cubic curve between a through lane and a parking space.</summary>
    /// <param name="path">The route to extend.</param>
    /// <param name="from">The start of the maneuver.</param>
    /// <param name="to">The end of the maneuver.</param>
    /// <param name="direction">The lane's forward unit vector, used for both endpoint tangents.</param>
    /// <param name="arriving"><see langword="true"/> to enter a space or <see langword="false"/> to merge back into traffic.</param>
    /// <param name="bicycle"><see langword="true"/> to use the shorter lane approach and longer rack alignment for a bicycle.</param>
    internal static void AddParkingCurve(Route path, Point from, Point to, Point direction, bool arriving, bool bicycle = false)
    {
        // Run parallel to the rail at the lock, but turn out soon enough
        // to clear a second bicycle parked up to .05 m short of its mark.
        var laneTangent = bicycle ? .35 : 3.35;
        var bayTangent = bicycle ? 1.7 : 1.0;
        var lead = arriving ? laneTangent : bayTangent;
        var tail = arriving ? bayTangent : laneTangent;
        Society.AddCurve(path, from, from + direction * lead, to - direction * tail, to);
    }

    /// <summary>
    /// Sweeps a vehicle at a fixed heading past ground-level obstacles, using the segment normal
    /// to account for reverse and diagonal movement.
    /// </summary>
    /// <param name="start">The vehicle's initial position.</param>
    /// <param name="end">Its proposed position after the move.</param>
    /// <param name="yaw">The vehicle heading in radians, independent of the direction of travel.</param>
    /// <param name="kind">The vehicle type used to size the footprint.</param>
    /// <returns><see langword="true"/> if the swept footprint clears every obstacle with the required margin.</returns>
    internal static bool ClearOfBuildings(Point start, Point end, double yaw, string kind)
    {
        var hull = Society.VehicleHull(start, yaw, kind);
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
                var radius = Math.Abs(travel.Dot(axis)) + Math.Abs(hull.Forward.Dot(axis)) * hull.Length +
                    Math.Abs(hull.Side.Dot(axis)) * hull.Width + Math.Abs(axis.X) * (wall.MaxX - wall.MinX) * .5 +
                    Math.Abs(axis.Z) * (wall.MaxZ - wall.MinZ) * .5;
                return Math.Abs(delta.Dot(axis)) >= radius + .05;
            }
            if (!Separated(hull.Side) && !Separated(hull.Forward) && !Separated(new Point(-travel.Z, travel.X).Normalized)) return false;
        }
        return true;
    }

    /// <summary>Projects a point onto the street centerline, clamping the projection to the lane's endpoints.</summary>
    /// <param name="lane">The directed lane whose congestion is being evaluated.</param>
    /// <param name="point">The observed vehicle position.</param>
    /// <returns>Distance in meters to the closest point on the street segment.</returns>
    private double LaneDistance(Lane lane, Point point)
    {
        var offset = point - town.Streets[lane.From].Position;
        var t = Math.Clamp(offset.Dot(lane.Direction), 0, lane.Length);
        return point.Distance(town.Streets[lane.From].Position + lane.Direction * t);
    }

    /// <summary>A* over directed lanes; connections encode legal junction turns and no reversing.</summary>
    /// <param name="start">ID of the vehicle's current lane.</param>
    /// <param name="goal">ID of the destination lane. Using the starting lane requests a circuit.</param>
    /// <returns>Lane IDs from start through goal, selected using distance, turn costs and congestion.</returns>
    /// <exception cref="InvalidOperationException">No legal route connects the two lanes.</exception>
    internal IReadOnlyList<int> FindLanePath(int start, int goal)
    {
        var epoch = (int)(town.Elapsed / 30);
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
                    for (var id = 0; id < town.Traffic; id++)
                    {
                        var c = town.Cars[id];
                        if (!c.Pending && !c.Parking && c.Velocity < .2 && LaneDistance(next, c.Position) < 2) congestion++;
                    }
                }
                var turn = 1 - lane.Direction.Dot(next.Direction);
                var cost = costs[current] + next.Length + turn * 2 + congestion * 6;
                if (costs.TryGetValue(next.Id, out var known) && cost >= known) continue;
                costs[next.Id] = cost; from[next.Id] = current;
                frontier.Enqueue(next.Id, cost + town.Streets[next.To].Position.Distance(town.Streets[lanes[goal].To].Position));
            }
        }
        if (!costs.ContainsKey(goal)) throw new InvalidOperationException("The directed lane graph has no legal route.");
        var path = new List<int> { goal };
        while (path[^1] != start) path.Add(from[path[^1]]);
        path.Reverse();
        if (lanePaths.Count > 2048) ClearLanePaths();
        return lanePaths[key] = path.ToArray();
    }
}
