using IsometricTownSimulation;
using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Layouts;
using IsometricTownSimulation.Residents;
using IsometricTownSimulation.Services.Police;
using IsometricTownSimulation.Transportation.Parking;
using IsometricTownSimulation.Transportation.Recovery;
using IsometricTownSimulation.Transportation.Roads;
using IsometricTownSimulation.Transportation.Vehicles;

public static class TrafficChecks
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void CheckParkingClearance()
    {
        var town = new TownSimulation(1946, true);
        town.Configure("traffic", 2);
        var car = town.Cars[0];
        var bay = town.Parking.Bays[car.CurrentBay];
        Check(!town.Parking.BlockedByAnotherVehicle(car, bay), "A vehicle does not block its own bay");

        // Put another vehicle over the same footprint without changing the reservation.
        var other = town.Cars[1];
        other.Position = bay.Position;
        other.Yaw = bay.Yaw;
        Check(!town.Parking.BlockedByAnotherVehicle(car, bay, placedCount: 1), "Setup included an unplaced vehicle");
        Check(town.Parking.BlockedByAnotherVehicle(car, bay), "An overlapping vehicle blocks the bay");
        other.Pending = true;
        Check(!town.Parking.BlockedByAnotherVehicle(car, bay), "A pending vehicle has no footprint on the road");
    }

    public static void Run()
    {
        var town = new TownSimulation(1946, true);
        var layout = town.Layout;
        TownSimulation.CheckRouteSamples();
        TownSimulation.CheckBodyProjections();
        CheckParkingClearance();
        new TownSimulation(1946, true).CheckCrosswalks();
        new TownSimulation(1946, true).CheckBlockedFuelDeparture();
        town.CheckSharedPaths();
        new TownSimulation(1946, false).CheckWalkingPaths();
        town.CheckWalkingPaths();
        town.CheckPlaygroundGate();
        new TownSimulation(1946, true).CheckParkedDetours();
        new TownSimulation(1946, true).CheckBicycleRefuge();
        town.CheckDetourAtCrossing();
        new TownSimulation(1946, true).CheckCottagePaths();
        new TownSimulation(1946, true).CheckBicycleRacks();
        new TownSimulation(1946, true).CheckTrafficIncidents();
        foreach (var (seconds, phase) in new[] { (0, "east-west"), (18, "east-amber"), (21, "clear"),
            (23, "north-south"), (41, "north-amber"), (44, "clear"), (46, "east-west") })
        {
            Check(TownLayout.SignalPhaseAt(9, seconds) == phase, $"First signal at {seconds}s");
            Check(TownLayout.SignalPhaseAt(10, seconds + 35) == phase, $"Second signal leads by 11s at {seconds}s");
        }
        Check(layout.ParkingBays.Count(b => !b.IsService) > 80, "An 80-car town needs spare destinations");
        Check(layout.ServiceBays.Length == 2, "Both pumps have dedicated service slots");
        foreach (var car in layout.SceneryCars)
        {
            var center = new Point(car.X, car.Z);
            Check(ParkingManager.ClearOfBuildings(center, center, car.Yaw, "sedan"), $"Scenery car {car.Id} clips a building");
        }
        foreach (var bay in layout.ParkingBays)
        {
            var center = new Point(bay.X, bay.Z);
            Check(ParkingManager.ClearOfBuildings(center, center, bay.Yaw, "delivery"), $"Parking bay {bay.Id} intersects a wall");
        }
        town.CheckParkingPaths();
        new TownSimulation(1946, true).CheckBlockedParkingTurns();
        new TownSimulation(2046, true).CheckQueuedParkingTurn();
        new TownSimulation(1946, true).CheckBlockedResponseBay();
        new TownSimulation(1946, true).CheckDetourBeforeDisabledLane();
        new TownSimulation(1946, true).CheckCommutes();
        town.CheckDistrictConnections();
        town.Configure("people", 300);
        town.Configure("traffic", 80);
        Check(town.Advance(0).Cars.Count(c => c.Active) == 80, "All vehicles fit when fully populated");
        town.CheckWalkingClearance();
        town.CheckSignalTraffic();
        new TownSimulation(1946, true).CheckClockTraffic();
        Console.WriteLine($"PASS · {layout.ParkingBays.Length} bays including two pumps, clear entry and exit paths, four working signals.");
    }
}

namespace IsometricTownSimulation
{
    // This partial class is compiled only into TownChecks. Inspect the exact
    // simulated curves and admissions without exposing mutable state to the UI.
    public sealed partial class TownSimulation
    {
        internal static void CheckRouteSamples()
        {
            // Keep a linear reference independent of the route's lower bound.
            // Include duplicated points, a tiny segment and a reversing approach.
            (Point Point, double? Yaw)[] input =
            [
                (new(0, 0), null), (new(0, 0), .3), (new(4, 0), null),
                (new(4, 0), .9), (new(4, 1e-10), null), (new(4, 3), null),
                (new(1, 3), Math.PI / 2), (new(1, 3), 0)
            ];
            var route = new Route();
            var lengths = new double[input.Length];
            for (var i = 0; i < input.Length; i++)
            {
                route.Add(input[i].Point, input[i].Yaw);
                if (i > 0) lengths[i] = lengths[i - 1] + input[i].Point.Distance(input[i - 1].Point);
            }
            double[] probes = [route.Length + 1, 0, 6, 4, -1, Math.BitDecrement(4), Math.BitIncrement(4), .. lengths];
            foreach (var d in probes)
            {
                var distance = Math.Clamp(d, 0, lengths[^1]);
                var i = Math.Max(1, Array.FindIndex(lengths, value => value >= distance));
                var a = input[i - 1].Point;
                var b = input[i];
                var delta = b.Point - a;
                var t = (distance - lengths[i - 1]) / Math.Max(.00001, lengths[i] - lengths[i - 1]);
                var reverse = b.Yaw.HasValue && delta.X * Math.Sin(b.Yaw.Value) + delta.Z * Math.Cos(b.Yaw.Value) < 0;
                if (route.At(d) != (a + delta * t, b.Yaw ?? Math.Atan2(delta.X, delta.Z), reverse))
                    throw new InvalidOperationException($"Indexed route disagrees with linear scan at {d}");
            }
            var turning = new Car { Route = route, Kind = "delivery" };
            var passing = new Car { Kind = "fire" };
            passing.Route.AddLine(new(6, 3), new(38, 3));
            foreach (var start in probes)
            foreach (var end in probes)
            {
                var expected = new List<(Point, Point, double)>();
                for (var i = 1; i < lengths.Length; i++)
                {
                    var length = lengths[i] - lengths[i - 1];
                    if (lengths[i] < start || lengths[i - 1] > end || length < 1e-9) continue;
                    var a = input[i - 1].Point;
                    var delta = input[i].Point - a;
                    Point Clip(double d) => a + delta * Math.Clamp((d - lengths[i - 1]) / length, 0, 1);
                    expected.Add((Clip(start), Clip(end), input[i].Yaw ?? Math.Atan2(delta.X, delta.Z)));
                }
                var range = route.SweptRuns(start, end);
                for (var pass = 0; pass < 2; pass++)
                {
                    var index = 0;
                    foreach (var run in range)
                        if (index >= expected.Count || run != expected[index++])
                            throw new InvalidOperationException($"Incorrect swept segment over {start} to {end}");
                    if (index != expected.Count) throw new InvalidOperationException("Missing swept segment");
                }

                // Check the whole-route shortcut against every segment, including
                // contact at a turn, a stationary obstacle and a distant vehicle.
                foreach (var offset in new[] { 0d, 2d, 20d })
                {
                    var parked = passing.Route.At(offset);
                    var hits = false;
                    var overlaps = false;
                    foreach (var run in expected)
                    {
                        hits |= Maneuvers.SweptBodiesOverlap(run, turning.Kind, (parked.Position, parked.Position, parked.Yaw), passing.Kind);
                        foreach (var other in passing.Route.SweptRuns(offset, passing.Route.Length))
                            overlaps |= Maneuvers.SweptBodiesOverlap(run, turning.Kind, other, passing.Kind);
                    }
                    if (Maneuvers.CorridorHits(turning, start, end, parked.Position, parked.Yaw, passing.Kind) != hits ||
                        Maneuvers.CorridorsOverlap(turning, start, end, passing, offset, passing.Route.Length) != overlaps)
                        throw new InvalidOperationException($"Route clearance changed over {start} to {end}");
                }
            }
        }

        internal static void CheckBodyProjections()
        {
            // Compare all body types with the original projections, including
            // both sides of exact contact and sweeps with a stationary body.
            string[] kinds = ["delivery", "fire", "bicycle", "sedan"];
            foreach (var kindA in kinds)
            foreach (var kindB in kinds)
            foreach (var yaw in new[] { 0, .19, Math.PI / 2, Math.PI })
            {
                var a = Society.VehicleHull(default, 0, kindA);
                var edge = a.Width + Society.VehicleHull(default, 0, kindB).Width + .05;
                foreach (var x in new[] { 0, Math.BitDecrement(edge), edge, Math.BitIncrement(edge), 3.5, 8 })
                {
                    var p = new Point(x, 0);
                    var b = Society.VehicleHull(p, yaw, kindB);
                    if (Society.VehicleFootprintsOverlap(default, 0, p, yaw, kindA, kindB) != Reference(a, b, default, default))
                        throw new InvalidOperationException("Vehicle overlap changed at a clearance boundary");
                    foreach (var travel in new[] { default(Point), new Point(1, 2), new Point(-2, 3) })
                    {
                        var end = p + travel;
                        var motion = new Point(3, 1);
                        if (Maneuvers.SweptBodiesOverlap((default, motion, 0), kindA, (p, end, yaw), kindB) != Reference(a, b, motion, end - p))
                            throw new InvalidOperationException("Swept vehicle overlap disagrees with reference projections");
                    }
                }
            }

            static bool Reference(BodyHull a, BodyHull b, Point travelA, Point travelB)
            {
                var separation = b.Center + travelB * .5 - a.Center - travelA * .5;
                static double Dot(Point u, Point v) => u.X * v.X + u.Z * v.Z;
                static double Extent(BodyHull h, Point path, Point axis) =>
                    h.Length * Math.Abs(Dot(h.Forward, axis)) + h.Width * Math.Abs(Dot(h.Side, axis)) + Math.Abs(Dot(path, axis)) * .5;
                Point[] axes = [a.Forward, a.Side, b.Forward, b.Side,
                    new Point(-travelA.Z, travelA.X).Normalized, new Point(-travelB.Z, travelB.X).Normalized];
                return axes.All(axis => axis.Length < .001 ||
                    Math.Abs(Dot(separation, axis)) < Extent(a, travelA, axis) + Extent(b, travelB, axis) + .05);
            }
        }

        internal void CheckSharedPaths()
        {
            foreach (var lane in Parking.Lanes)
            {
                var legal = Parking.Lanes.Where(next => next.From == lane.To && next.To != lane.From);
                var loop = Parking.FindLanePath(lane.Id, lane.Id);
                if (!legal.SequenceEqual(Parking.LaneSuccessors[lane.Id]) || loop.Count < 3 || loop[0] != lane.Id ||
                    loop[1] != legal.First().Id || loop[^1] != lane.Id)
                    throw new InvalidOperationException("Lane order or legal return circuit changed");
            }
            Parking.ClearLanePaths();
            var route = FindPath(walks, 0, 15);
            var first = new Resident { Path = new ArraySegment<int>(route).Slice(1) };
            var second = new Resident { Path = new ArraySegment<int>(FindPath(walks, 0, 15)).Slice(1) };
            first.Path = first.Path.Slice(1);
            if (first.Path.Array != second.Path.Array || !first.Path.SequenceEqual(route.Skip(2)) ||
                !second.Path.SequenceEqual(route.Skip(1)) || string.Join(",", first.Path) != string.Join(",", route.Skip(2)))
                throw new InvalidOperationException("Shared routes need independent remaining waypoints and diagnostics");
        }

        internal void CheckWalkingPaths()
        {
            foreach (var node in walks)
            {
                if (node.Entrance && WalkDetours.NearestWalkNode(node.Position) != node.Id)
                    throw new InvalidOperationException($"Cannot rejoin the network at door {node.Id}");
                foreach (var end in node.Edges.Where(id => id > node.Id))
                    if (!SceneGeometry.WalkingPathClear(node.Position, walks[end].Position))
                        throw new InvalidOperationException($"Walking link {node.Id} to {end} crosses a fixture");
            }
            if (!Autonomous) return; // Only the larger town reserves activity slots and bicycle stands.
            foreach (var slot in TownLayout.ActivitySlots.Values.SelectMany(slots => slots))
            {
                var aisle = walks[ActivityLocations.Approaches[slot.Id]].Position;
                var target = new Point(slot.X, slot.Z);
                if (!SceneGeometry.WalkingPathClear(aisle, target, slot) ||
                    !SceneGeometry.WalkingPathClear(target, aisle, slot))
                    throw new InvalidOperationException($"Blocked approach to {slot.Id}");
                if (slot.SeatId != null && SceneGeometry.WalkingPositionClear(target))
                    throw new InvalidOperationException($"Passersby can walk through {slot.Id}");
            }
            foreach (var (stand, node) in Bicycles.Approaches)
                if (!SceneGeometry.WalkingPathClear(stand, walks[node].Position))
                    throw new InvalidOperationException($"Blocked bicycle stand near {node}");

            // Clear endpoints can still straddle a fountain or a narrow fence.
            var left = new Point(-2, 1.5);
            var right = new Point(6, 1.5);
            if (!SceneGeometry.WalkingPositionClear(left) || !SceneGeometry.WalkingPositionClear(right) ||
                SceneGeometry.WalkingPathClear(left, right) || SceneGeometry.WalkingPositionClear(new(5.7, 1.5)) ||
                SceneGeometry.WalkingPathClear(new(12, 78), new(12, 79.5)) ||
                !SceneGeometry.WalkingPathClear(new(4.4, 71.1), new(14.9, 71.1)))
                throw new InvalidOperationException("Walker width or swept ground clearance is wrong");
        }

        // A disruption can leave a walker between the gatepost and the sidewalk.
        internal void CheckPlaygroundGate()
        {
            var library = walks.Single(w => w.Position == new Point(-4.4, 71.1));
            var walker = new Resident { Position = new(2.81, 71.921), Pace = 1, Path = new([library.Id]) };
            walker.Node = WalkDetours.NearestWalkNode(walker.Position);
            Society.RebuildSpatialIndex();
            for (var i = 0; i < 250 && walker.Path.Count > 0; i++)
            {
                var from = walker.Position;
                FollowWalkingPath(walker, FixedStep, true);
                if (!SceneGeometry.WalkingPathClear(from, walker.Position))
                    throw new InvalidOperationException("Walker clipped the playground gate");
            }
            if (walker.Position != library.Position) throw new InvalidOperationException("Walker stranded beside the gate");
        }

        // Each occupied bay can force a different turn into nearby street furniture.
        // Walk the affected edges in both directions using the regular movement loop.
        internal void CheckParkedDetours()
        {
            foreach (var car in cars) car.Pending = true;
            var parked = cars[0];
            parked.Pending = false;
            parked.Parking = true;
            foreach (var bay in Parking.Bays)
            {
                parked.Kind = bay.IsBicycle ? "bicycle" : "delivery";
                parked.Position = bay.Position;
                parked.Yaw = bay.Yaw;
                parked.CurrentBay = bay.Id;
                Society.RebuildSpatialIndex();
                foreach (var node in walks)
                foreach (var end in node.Edges)
                {
                    var target = walks[end].Position;
                    if (IsCrosswalk(node.Id, end) || WalkDetours.WalkingBodyClear(node.Position, target, parked)) continue;
                    var n = new Resident { Node = node.Id, Position = node.Position, Pace = 1, Path = new([end]) };
                    for (var step = 0; n.Path.Count > 0 && step < 1400; step++)
                    {
                        var from = n.Position;
                        FollowWalkingPath(n, FixedStep, true);
                        if (!SceneGeometry.WalkingPathClear(from, n.Position) || Society.VehicleBlocksStep(from, n.Position))
                            throw new InvalidOperationException($"Pedestrian clipped scenery or a vehicle at bay {bay.Id}");
                    }
                    if (n.Position != target)
                        throw new InvalidOperationException($"Parked bay {bay.Id} blocks {node.Id} to {end}");
                }
            }
        }

        // A rider turning into the second space must not pin a walker against
        // the first bicycle and keep the adjacent crossing reserved indefinitely.
        internal void CheckBicycleRefuge()
        {
            var rack = Bicycles.Racks.Single(r => r.Name == "Maple Court");
            var bay = Parking.Bays[rack.Spaces[1].Id];
            var locked = cars[0];
            var rider = cars[1];
            foreach (var car in cars) car.Pending = car != rider && car != locked;
            locked.Kind = rider.Kind = "bicycle";
            locked.Position = Parking.Bays[rack.Spaces[0].Id].Position;
            locked.Yaw = bay.Yaw;
            rider.Trip = true;
            rider.Status = "Yielding to a neighbor";
            rider.Route = new Route();
            rider.Route.Add(bay.Approach);
            ParkingManager.AddParkingCurve(rider.Route, bay.Approach, bay.Position, bay.Direction, true, true);
            rider.Distance = rider.Route.Length - .32;
            (rider.Position, rider.Yaw, _) = rider.Route.At(rider.Distance);
            Society.RebuildSpatialIndex();

            var walker = new Resident { Position = new(-26.34, 79.98), Pace = 1 };
            // A second pedestrian in the same pinch point must not prevent the first moving away.
            neighbors[2].Position = walker.Position;
            var turn = rider.Route.At(rider.Distance + .05);
            if (!Courtesy.GiveDriverRoom(walker, FixedStep) || walker.CourtesyPoint is not { } refuge ||
                !SceneGeometry.WalkingPathClear(walker.Position, refuge) || Society.VehicleBlocksStep(walker.Position, refuge) ||
                Society.PointInsideVehicle(refuge, turn.Position, turn.Yaw, rider.Kind))
                throw new InvalidOperationException("No safe refuge between a locked bicycle and a turning rider");

            // Distance normalization treats this rounding remainder as zero.
            walker.Position = refuge + new Point(.000002, 0);
            walker.CourtesyUntil = elapsed;
            rider.Pending = true;
            Society.RebuildSpatialIndex();
            Courtesy.GiveDriverRoom(walker, FixedStep);
            if (walker.CourtesyPoint != null) throw new InvalidOperationException("Walker never left the refuge");
        }

        internal void CheckWalkingClearance()
        {
            Society.RebuildSpatialIndex();
            // Compare with a full fleet scan, including points on either side
            // of grid boundaries and a driver stepping out beside their own car.
            foreach (var car in cars.Where(c => !c.Pending))
            {
                Verify(car.Position, car.Position, null);
                Verify(car.Position, car.Position, car);
                for (var angle = 0; angle < 16; angle++)
                {
                    var direction = new Point(Math.Cos(angle * Math.PI / 8), Math.Sin(angle * Math.PI / 8));
                    foreach (var distance in new[] { 1.1, 2.4, 3.1, 4.1 })
                    {
                        var next = car.Position + direction * distance;
                        Verify(next - direction * .1, next, null);
                    }
                }
            }

            void Verify(Point origin, Point next, Car? except)
            {
                // Use the original strict padded bounds. Subtracting half-length
                // before comparing to .15 rounds differently on the boundary.
                var expected = cars.Take(traffic).Any(car =>
                {
                    if (car.Pending || car == except) return false;
                    var hull = Society.VehicleHull(car.Position, car.Yaw, car.Kind);
                    var delta = next - hull.Center;
                    return Math.Abs(delta.X * hull.Forward.X + delta.Z * hull.Forward.Z) < hull.Length + .15 &&
                        Math.Abs(delta.X * hull.Side.X + delta.Z * hull.Side.Z) < hull.Width + .15;
                });
                if (Society.VehicleBlocksStep(next, next, except) != expected)
                    throw new InvalidOperationException($"Vehicle position check disagrees with full footprint scan at ({next.X}, {next.Z})");
                var blocked = cars.Take(traffic).Any(car => !car.Pending && car != except &&
                    !WalkDetours.WalkingBodyClear(origin, next, car));
                if (Society.VehicleBlocksStep(origin, next, except) != blocked)
                    throw new InvalidOperationException($"Vehicle step check disagrees with full segment scan at ({next.X}, {next.Z})");
            }
        }

        internal void CheckDistrictConnections()
        {
            // All four previous end-of-road intersections now lead to the
            // new street. Check both directions, including every turn back.
            var lastRow = (RoadZ.Length - 1) * RoadX.Length;
            var extension = Parking.Lanes.Where(l => l.From >= lastRow || l.To >= lastRow).ToArray();
            if (extension.Length != 2 * (RoadX.Length + RoadX.Length - 1 + 6))
                throw new InvalidOperationException("The new street row needs two-way links at every existing avenue");
            var downtown = Parking.Lanes.First(l => l.From == 0 && l.To == 1);
            foreach (var lane in extension)
            {
                var approach = Parking.FindLanePath(downtown.Id, lane.Id);
                var departure = Parking.FindLanePath(lane.Id, downtown.Id);
                if (approach[^1] != lane.Id || departure[^1] != downtown.Id)
                    throw new InvalidOperationException("An extension lane cannot be reached and left");
            }
            Parking.ClearLanePaths();

            foreach (var id in new[] { "tavern", "press", "home-7", "home-8" })
            {
                var site = Layout.Sites.Single(s => s.Id == id);
                var door = walks.Single(w => w.Entrance && w.Position == new Point(site.X, site.Z));
                var path = FindPath(walks, 0, door.Id);
                var residential = site.FacingX != 0;
                var road = residential ? 90 : 66;
                var crossed = path.Zip(path.Skip(1)).Any(edge =>
                    edge.First < StreetCornerCount && edge.Second < StreetCornerCount &&
                    edge.First / 4 == edge.Second / 4 && streets[edge.First / 4].Position.Z == road &&
                    walks[edge.First].Position.Z < road && walks[edge.Second].Position.Z > road);
                if (!crossed || door.Outward != new Point(site.FacingX, site.FacingZ) ||
                    Math.Abs(door.Position.Z - (residential ? 100 : 84.9)) > .001)
                    throw new InvalidOperationException($"{id} needs a connected doorway and a legal crossing from downtown");
            }
            var links = extension.Where(l => l.Length == 20).ToArray();
            var bays = Parking.Bays.Where(b => !b.IsBicycle && links.Contains(Parking.Lanes[b.LaneId])).ToArray();
            if (links.Length != 8 || bays.Length == 0 || bays.Any(b => b.Position.Z != 100) ||
                bays.Select(b => b.LaneId).Distinct().Count() != bays.Length)
                throw new InvalidOperationException("Only one mid-block bay fits per short lane beside the courts");
            var rail = Bicycles.Racks.Single(r => r.Name == "North Elm Court");
            if (rail.Z != 100 || rail.Spaces.Length != 2 ||
                rail.Spaces.Any(s => bays.Any(b => b.LaneId == Parking.Bays[s.Id].LaneId)))
                throw new InvalidOperationException("The North Elm Court rack needs its own curb");
            var garden = Layout.Garden!;
            foreach (var (a, b) in garden.Path.Zip(garden.Path.Skip(1)))
            {
                var bend = walks.Single(n => n.Position == new Point(a.X, a.Z));
                if (!bend.Edges.Any(i => walks[i].Position == new Point(b.X, b.Z)))
                    throw new InvalidOperationException("A bend in the garden path is missing from navigation");
            }
            foreach (var seat in garden.Benches.SelectMany(b => TownLayout.ActivitySlots[b.Id]))
            {
                var path = FindPath(walks, 0, ActivityLocations.Approaches[seat.Id]);
                if (path.Length < 2 || walks[path[^1]].Position.Distance(new Point(seat.X, seat.Z)) > 1.01)
                    throw new InvalidOperationException($"No path from downtown to {seat.Id}");
            }
            // A time jump or a parked car can leave a walker mid-block.
            // The closest door or bench is sometimes behind a wall or hedge.
            foreach (var p in new[] { new Point(-32.2, 71.1), new Point(32.2, 71.1),
                new Point(-9.35, 95.1), new Point(9.35, 104.9) })
            {
                var join = walks[WalkDetours.NearestWalkNode(p)].Position;
                if (Math.Abs(join.Z - p.Z) > .01 || WalkDetours.CrossesRoad(p, join))
                    throw new InvalidOperationException($"Walkers at {p.X},{p.Z} must join along the sidewalk");
            }
            // Two approaches tie by distance here, even though their squared
            // distances differ slightly. A call in the road uses the first one.
            var roadCall = new Point(19, 6);
            if (WalkDetours.NearestWalkNode(roadCall) != walks.MinBy(w => w.Position.Distance(roadCall))!.Id)
                throw new InvalidOperationException("A roadway call changed its fallback sidewalk");
            if (!Parking.Bays.Any(b => b.Position.Z > RoadZ[^1]))
                throw new InvalidOperationException("The new street lacks parking for arriving drivers");
        }

        internal void CheckParkingPaths()
        {
            static string[] Bodies(ParkingBay bay) => bay.IsBicycle ? ["bicycle"] : ["delivery", "sedan"];
            var signs = Layout.StopSigns;
            foreach (var bay in Parking.Bays)
            {
                var bodies = Bodies(bay);
                var lane = Parking.Lanes[bay.LaneId];
                foreach (var kind in bodies)
                    if (walks.Any(w => Society.PointInsideVehicle(w.Position, bay.Position, bay.Yaw, kind)))
                        throw new InvalidOperationException($"A parked {kind} at {bay.Id} blocks a walking waypoint");
                if (!bay.IsService)
                {
                    if (bay.Approach.Distance(streets[lane.From].Position + new Point(-lane.Direction.Z, lane.Direction.X) * ParkingManager.LaneOffset) < 4.4 ||
                        bay.Exit.Distance(streets[lane.To].Position + new Point(-lane.Direction.Z, lane.Direction.X) * ParkingManager.LaneOffset) < 4.4)
                        throw new InvalidOperationException($"Bay {bay.Id} would reverse into an intersection turn");
                    var stand = Society.VehicleDoorStand(new Car { Position = bay.Position, Yaw = bay.Yaw, CurrentBay = bay.Id });
                    var join = walks[WalkDetours.NearestWalkNode(stand)].Position;
                    if (!SceneGeometry.WalkingPathClear(stand, join))
                        throw new InvalidOperationException($"A driver leaving bay {bay.Id} clips an obstacle");
                    if (WalkDetours.CrossesRoad(stand, join))
                        throw new InvalidOperationException($"A driver leaving bay {bay.Id} would jaywalk");
                }
                if (Layout.SignalSites.Any(s => s.Node == lane.To))
                {
                    var toJunction = streets[lane.To].Position - bay.Exit;
                    var distance = toJunction.X * lane.Direction.X + toJunction.Z * lane.Direction.Z;
                    if (distance < StopGap + 3)
                        throw new InvalidOperationException($"Bay {bay.Id} exits directly into the traffic signal queue");
                }
                var path = new Route();
                path.Add(bay.Approach);
                ParkingManager.AddParkingCurve(path, bay.Approach, bay.Position, bay.Direction, true, bay.IsBicycle);
                ParkingManager.AddParkingCurve(path, bay.Position, bay.Exit, bay.Direction, false, bay.IsBicycle);
                var adjacent = Parking.Bays.Where(other => other != bay && other.Position.Distance(bay.Position) < 14).ToArray();
                foreach (var run in path.SweptRuns(0, path.Length))
                foreach (var kind in bodies)
                {
                    if (!ParkingManager.ClearOfBuildings(run.A, run.B, run.Yaw, kind))
                        throw new InvalidOperationException($"{kind} clips an obstacle entering or leaving bay {bay.Id}");
                    // A turned octagonal sign projects farther into a pullout than its pole.
                    foreach (var sign in signs)
                    {
                        var center = new Point(sign.X, sign.Z);
                        if (center.Distance(run.B) > 5) continue;
                        var hull = Society.VehicleHull(run.B, run.Yaw, kind);
                        for (var i = -6; i <= 6; i++)
                            if (Society.VehicleClearance(center + new Point(0, i * .1), hull) < .15)
                                throw new InvalidOperationException($"Stop sign at junction {sign.Node} obstructs bay {bay.Id}");
                    }
                    foreach (var other in adjacent)
                    foreach (var parked in Bodies(other))
                        if (Maneuvers.SweptBodiesOverlap(run, kind, (other.Position, other.Position, other.Yaw), parked))
                            throw new InvalidOperationException($"{kind} at {bay.Id} is blocked by {parked} at {other.Id}");
                    foreach (var prop in TownLayout.ParkedScenery)
                    {
                        var position = new Point(prop.X, prop.Z);
                        if (Maneuvers.SweptBodiesOverlap(run, kind, (position, position, prop.Yaw), "sedan"))
                            throw new InvalidOperationException($"Scenery car {prop.Id} blocks bay {bay.Id}");
                    }
                }
            }
        }

        // Trace a stationary queue all the way to a physical breakdown.
        // Every link must block the next six metres of a driver's actual
        // route or prevent a clear exit from the intersection at their stop.
        internal bool BreakdownInPath(int id, HashSet<int>? checkedCars = null)
        {
            if (!Events.Breakdowns.HasBreakdowns) return false;
            var car = cars[id];
            if (car.Broken) return Events.Breakdowns.IsBroken(id);
            if (!car.Trip || !(checkedCars ??= []).Add(id)) return false;
            var end = car.Distance + 6;
            var stop = car.Route.Stops.FirstOrDefault(s => s.Distance >= car.Distance && s.Distance <= car.Distance + 9);
            if (stop is not null && !HasExitRoom(car, stop))
                end = stop.ExitDistance ?? stop.Distance + 9;
            end = Math.Min(end, car.Route.Length);
            foreach (var other in cars)
            {
                if (other.Pending || other.Velocity >= .05 || checkedCars.Contains(other.Id) ||
                    (!other.Broken && !other.Trip) || car.Position.Distance(other.Position) > end - car.Distance + 7) continue;
                if (Maneuvers.CorridorHits(car, car.Distance, end, other.Position, other.Yaw, other.Kind) &&
                    BreakdownInPath(other.Id, checkedCars)) return true;
            }
            return false;
        }

        internal void CheckBlockedParkingTurns()
        {
            // Reproduce the delivery trucks at the southwest approach to the
            // market. Each truck's final turn clips the other's stopped nose.
            Configure("traffic", 0);
            traffic = 16;
            var pair = cars.Take(traffic).Where(c => c.Kind == "delivery" && c.Id != VehicleRecovery.Wrecker).Take(2).ToArray();
            void StageTruck(Car truck, int from, Point destination)
            {
                var inbound = Parking.Lanes.Single(l => l.From == from && l.To == 13);
                var bay = Parking.Bays.Single(b => b.Position.Distance(destination) < .01);
                var direction = inbound.Direction;
                truck.Position = streets[13].Position - direction * 8.41 + new Point(-direction.Z, direction.X) * ParkingManager.LaneOffset;
                truck.Yaw = Math.Atan2(direction.X, direction.Z);
                truck.Pending = truck.Parking = false;
                truck.StopTime = 32;
                Society.FollowLanes(truck, [inbound.Id, bay.LaneId], bay, null);
            }
            StageTruck(pair[0], 17, new(-5.85, 47.4));
            StageTruck(pair[1], 14, new(-24.4, 57.7));
            Society.RebuildSpatialIndex();
            if (pair.Any(t => HasExitRoom(t, t.Route.Stops.Single())))
                throw new InvalidOperationException("Expected two conflicting parking turns");
            var first = pair[0];
            var position = first.Position;
            var target = first.TargetBay;
            foreach (var truck in pair) Parking.TryAlternateParking(truck);
            if (first.Position != position || first.TargetBay != target || Parking.Bays[target].CarId != first.Id ||
                first.Route.Stops.Count < 2 || !HasExitRoom(first, first.Route.Stops[0]) || pair[1].Route.Stops.Count != 1)
                throw new InvalidOperationException("One truck should take a legal circuit while keeping its reserved bay");
        }

        internal void CheckQueuedParkingTurn()
        {
            // A westbound delivery van needs a deep pullout. Its final turn
            // reaches the queue behind the breakdown, but not the breakdown.
            Configure("traffic", 0);
            traffic = 34;
            foreach (var c in cars.Take(traffic)) c.Pending = true;
            var van = cars[33];
            var inbound = Parking.Lanes.Single(l => l.From == 9 && l.To == 8);
            var bay = Parking.Bays.Single(b => b.Position.Distance(new(-40.4, -5.85)) < .01);
            van.Position = new(-38.6, 18.35);
            van.Yaw = -Math.PI / 2;
            van.Pending = van.Parking = false;
            van.CurrentBay = -1;
            van.TripX = bay.Position.X;
            van.TripZ = bay.Position.Z;
            van.StopTime = 15;
            Society.FollowLanes(van, [inbound.Id, bay.LaneId], bay, null);
            var motor = cars[22];
            motor.Position = new(-48.65, 4);
            motor.Yaw = 0;
            motor.Pending = false;
            motor.Broken = true;
            var blocked = Parking.Lanes.Single(l => l.From == 4 && l.To == 8);
            var onward = Parking.Lanes.Single(l => l.From == 8 && l.To == 12);
            var incident = Intelligence!.NotifyEvent("breakdown", "Queue by the shops", -48.65, 4, 3600, motor.Id);
            Events.Breakdowns.Update();
            Recovery.RegisterRepair(new(motor, incident, 0, blocked, onward) { Stage = RecoveryStage.Responding });
            if (!HasExitRoom(van, van.Route.Stops.Single()))
                throw new InvalidOperationException("The stalled motor should be clear of the turn");
            var queued = cars[27];
            queued.Position = new(-48.65, -.70);
            queued.Yaw = 0;
            queued.Pending = queued.Parking = false;
            queued.Trip = true;
            Society.RebuildSpatialIndex();
            if (HasExitRoom(van, van.Route.Stops.Single()))
                throw new InvalidOperationException("The queue should block the pullout");
            var position = van.Position;
            Parking.TryAlternateParking(van);
            if (van.Position != position || van.TargetBay < 0 || van.TargetBay == bay.Id ||
                bay.CarId != -1 || Parking.Bays[van.TargetBay].CarId != van.Id)
                throw new InvalidOperationException("Driver failed to reroute away from the breakdown queue");
        }

        internal void CheckDetourBeforeDisabledLane()
        {
            // A long westbound queue at the lights blocks the wrecker's
            // northbound pullout from Miller's. Turn onto a different block.
            Configure("traffic", 0);
            var car = cars[30];
            var inbound = Parking.Lanes.Single(l => l.From == 14 && l.To == 10);
            var stalled = Parking.Lanes.Single(l => l.From == 10 && l.To == 9);
            var onward = Parking.Lanes.Single(l => l.From == 9 && l.To == 5);
            var bay = Parking.Bays.First(b => Parking.Lanes[b.LaneId].From == 5 && Parking.Lanes[b.LaneId].To != 9 && Parking.CanUseBay(car, b));
            var incident = Intelligence!.NotifyEvent("breakdown", "Blocked lane", -1, 18.35, 3600, 16);
            Recovery.RegisterRepair(new(cars[16], incident, 0, stalled, onward) { Stage = RecoveryStage.Responding });
            var line = new Point(21.65, 28.4);
            car.Position = line;
            car.Yaw = Math.PI;
            car.StopTime = 14;
            Society.FollowLanes(car, [inbound.Id, stalled.Id, onward.Id, bay.LaneId], bay, null);
            Parking.TryAlternateParking(car);
            if (car.Position != line || car.Route.Stops[0].Node != 10 || car.Route.Stops[1].Node == 9 ||
                car.TargetBay != bay.Id || bay.CarId != car.Id || car.StopTime < 14)
                throw new InvalidOperationException("A driver should reroute around a tow and keep the original bay and queue priority");
        }

        // A motor and its queue obstruct the last turn toward a fight.
        // The responding officer needs another curb, while the return trip
        // must still end at the police station.
        internal void CheckBlockedResponseBay()
        {
            Configure("traffic", 0);
            traffic = 3;
            var inbound = Parking.Lanes.Single(l => l.From == 7 && l.To == 6);
            var closed = Parking.Lanes.Single(l => l.From == 6 && l.To == 10);
            var target = Parking.Bays.Single(b => b.LaneId == closed.Id && Math.Abs(b.Position.Z + 5.85) < .01);
            var stalled = cars[2];
            stalled.Pending = false;
            stalled.Broken = true;
            stalled.Position = new(18.35, -5.37);
            stalled.Yaw = 0;
            Recovery.RegisterRepair(new(stalled, new() { Id = "test", Kind = "breakdown", Title = "Breakdown" },
                0, closed, Parking.Lanes.Single(l => l.From == 10 && l.To == 14)));
            var wagon = cars[PoliceDispatch.Wagon];
            wagon.Pending = wagon.Parking = false;
            wagon.Position = new(28.4, -21.65);
            wagon.Yaw = -Math.PI / 2;
            wagon.StopTime = 13;
            wagon.TripX = 11.4;
            wagon.TripZ = -8.3;
            Society.FollowLanes(wagon, [inbound.Id, closed.Id], target, null);
            var position = wagon.Position;
            Society.RebuildSpatialIndex();
            Police.Run = new(PoliceDispatch.DeskOfficer, target) { Stage = PoliceStage.Return };
            Parking.TryAlternateParking(wagon);
            if (wagon.TargetBay != target.Id) throw new InvalidOperationException("Redirected a booking trip");
            Police.Run.Stage = PoliceStage.Outward;
            Parking.TryAlternateParking(wagon);
            if (wagon.Position != position || wagon.TargetBay == target.Id || target.CarId != -1 ||
                Police.Run.Curb.Id != wagon.TargetBay || Police.Run.Curb.CarId != PoliceDispatch.Wagon ||
                Police.Run.Curb.LaneId == closed.Id || wagon.Route.Stops[0].Node != inbound.To)
                throw new InvalidOperationException("Police wagon failed to reroute from a blocked final turn");
        }

        internal void CheckClockTraffic()
        {
            Configure("people", 300);
            Configure("traffic", 80);
            Configure("dayCycle", true);
            var previous = new Point?[population];
            var foot = new double[population];
            var driver = new double[traffic];
            var longestFoot = 0d;
            var longestDrive = 0d;
            var blocked = new double[traffic];
            var longestRoadblock = 0d;
            var tick = 0;
            var crossed = false;
            var drove = false;
            var frontage = RoadZ[^1] - TownLayout.SidewalkOffset;

            void Step(bool jumped = false)
            {
                var snapshot = Advance(FixedStep);
                CheckVisitorClearance();
                if (tick++ % 20 == 0 || jumped) SocietyChecks.VerifyFootprints(snapshot);
                foreach (var c in snapshot.Cars)
                {
                    drove |= c.Active && c.Z >= frontage && Math.Abs(c.Velocity) > .2;
                    driver[c.Id] = c.Active && c.Occupants!.Length > 0 && !c.Broken && Math.Abs(c.Velocity) < .05
                        ? driver[c.Id] + FixedStep : 0;
                    longestDrive = Math.Max(longestDrive, driver[c.Id]);
                    if (driver[c.Id] == 0) blocked[c.Id] = 0;
                    else if (BreakdownInPath(c.Id)) blocked[c.Id] += FixedStep;
                    longestRoadblock = Math.Max(longestRoadblock, blocked[c.Id]);
                    if (driver[c.Id] >= 180)
                        throw new InvalidOperationException($"Car {c.Id} stuck at {c.X:F2}, {c.Z:F2} at {hour:F2}h ({c.Status}), including {blocked[c.Id]:F1}s in a breakdown queue. " +
                            $"Bays {cars[c.Id].CurrentBay} to {cars[c.Id].TargetBay}, distance {cars[c.Id].Distance:F2}, blocked by {cars[c.Id].BlockedBy}. " +
                            string.Join(" / ", Society.NearbyResidents(cars[c.Id].Position, 8).Select(p =>
                                $"#{p.Id} ({p.Position.X:F2},{p.Position.Z:F2}) {p.Activity} {p.State}, crossing={p.Crossing}, yielding={p.CourtesyPoint.HasValue}")));
                }
                foreach (var n in snapshot.Neighbors)
                {
                    // Compare successive outdoor poses, excluding interior and vehicle transitions.
                    var resident = neighbors[n.Id];
                    var from = previous[n.Id];
                    previous[n.Id] = n.Active && !n.Inside && n.VehicleId == null && resident.VisitStage.Length == 0
                        ? resident.Position : null;
                    if (!jumped && n.Walking && from is { } start && previous[n.Id] is { } end &&
                        !SceneGeometry.WalkingPathClear(start, end, resident.Seat))
                        throw new InvalidOperationException($"Walker {n.Id} crossed a fixture at {hour:F2}h ({n.State}) from ({start.X:F2}, {start.Z:F2}) to ({end.X:F2}, {end.Z:F2})");
                    crossed |= n.Active && n.Z >= frontage && n.State == "crossing";
                    foot[n.Id] = n.State is "Waiting for a clear path" or "Waiting to cross" or "Waiting for a vehicle to clear" or "Waiting for a vehicle to clear the doorway"
                        ? foot[n.Id] + FixedStep : 0;
                    longestFoot = Math.Max(longestFoot, foot[n.Id]);
                    if (foot[n.Id] >= 180)
                        throw new InvalidOperationException($"Walker {n.Id} stuck at {n.X:F2}, {n.Z:F2} at {hour:F2}h ({n.State})");
                }
            }

            // Run from a busy afternoon through midnight, morning and back.
            var start = hour;
            var wrapped = false;
            while (!wrapped || hour < start)
            {
                Step();
                if (hour < start) wrapped = true;
                if (elapsed > 24 / TownHoursPerSecond + 1)
                    throw new InvalidOperationException("The moving clock did not complete a day");
            }
            if (!crossed || !drove) throw new InvalidOperationException("Residents and drivers should use the new street");

            // Time jumps during committed walks and drives must preserve the same
            // footprint and waiting limits as the continuous clock.
            Configure("dayCycle", false);
            foreach (var time in new[] { 22.5, 0, 2.5, 7.5, 12.5 })
            {
                Configure("time", time);
                for (var i = 0; i < 45 * 20; i++) Step(i == 0);
            }
            Console.WriteLine($"Full day and clock jumps passed with longest waits of {longestDrive:F1}s driving, {longestRoadblock:F1}s in a breakdown queue and {longestFoot:F1}s walking.");
        }

        internal void CheckCottagePaths()
        {
            foreach (var c in Layout.Cottages)
            {
                var door = walks[EntranceNode(c.Door)];
                var gate = walks[door.Edges.Single()];
                var sides = gate.Edges.Where(id => id != door.Id).Select(id => walks[id]).ToArray();
                if (gate.Position != c.Gate || door.Outward != c.Outward || sides.Length < 2 ||
                    sides.Any(n => WalkDetours.CutsThroughLot(n.Position, gate.Position) ||
                        WalkDetours.CrossesRoad(n.Position, gate.Position)))
                    throw new InvalidOperationException($"Missing sidewalk approach at {c.Family}");
                var corner = walks.Take(StreetCornerCount).MinBy(w => w.Position.Distance(c.Door))!;
                if (!WalkDetours.CutsThroughLot(corner.Position, c.Door))
                    throw new InvalidOperationException($"Unprotected garden shortcut at {c.Family}");
                var patch = c.Gate + new Point(c.FacingZ, -c.FacingX) * c.YardOffset;
                if (!WalkDetours.CutsThroughLot(patch, patch - c.Outward * c.Sidewalk))
                    throw new InvalidOperationException($"Unprotected vegetable garden at {c.Family}");
            }
            for (var i = 0; i < 3; i++)
            {
                var mark = Brain.Site("mailbox-" + i);
                if (Mailbox(i) != new Point(mark.X, mark.Z) || MailboxYaw(i) != Math.PI / 2)
                    throw new InvalidOperationException("The carrier must stand at the box facing the slot");
            }

            // Walk every edge past a cottage in both directions, including
            // when the longest parked vehicle fills each of the two bays.
            foreach (var car in cars) car.Pending = true;
            foreach (var parked in new[] { false, true })
            {
                var bays = Parking.Bays.Where(b => b.Position.X == 24.4 && b.Position.Z < 15).ToArray();
                if (bays.Length != 2) throw new InvalidOperationException("Missing cottage curb bays");
                for (int i = 0; i < bays.Length; i++)
                {
                    var car = cars[i];
                    car.Pending = !parked;
                    car.Kind = "delivery"; car.Parking = true; car.CurrentBay = bays[i].Id;
                    car.Position = bays[i].Position; car.Yaw = bays[i].Yaw;
                }
                Society.RebuildSpatialIndex();
                foreach (var a in walks.Where(n => n.Position.X is > 25 and < 42 && n.Position.Z is > -38 and < 15))
                foreach (var b in a.Edges.Select(id => walks[id]))
                {
                    if (IsCrosswalk(a.Id, b.Id) || WalkDetours.CrossesRoad(a.Position, b.Position)) continue;
                    var n = new Resident { Node = a.Id, Position = a.Position, Pace = 1, Path = new([b.Id]) };
                    for (int step = 0; n.Path.Count > 0 && step < 800; step++)
                    {
                        var prior = n.Position;
                        FollowWalkingPath(n, FixedStep, true);
                        if (WalkDetours.CutsThroughLot(prior, n.Position))
                            throw new InvalidOperationException($"Walk {a.Id} to {b.Id} crosses a garden near {prior.X:F2}, {prior.Z:F2}");
                    }
                    if (n.Position != b.Position)
                        throw new InvalidOperationException($"Walk {a.Id} to {b.Id} stopped at {n.Position.X:F2}, {n.Position.Z:F2}");
                }
            }
        }

        internal void CheckDetourAtCrossing()
        {
            // The west side of this T is continuous pavement. Exercise the
            // marked crossing on the east side with the same stale detour.
            var start = walks[17].Position - new Point(0, .06);
            var n = new Resident
            {
                Node = 17, Position = start, Pace = 1, Path = new ArraySegment<int>([18]),
                Detour = [walks[17].Position], DetourGoal = walks[17].Position
            };
            FollowWalkingPath(n, .05, true);
            if (n.Detour.Count != 0 || n.DetourGoal.HasValue || n.Position != start && !n.Crossing)
                throw new InvalidOperationException("A stale curb detour bypassed crossing admission");
        }

        internal void CheckSignalTraffic()
        {
            var admitted = new HashSet<(int, int)>();
            var used = new HashSet<int>();
            var signals = Layout.SignalSites;
            for (var tick = 0; tick < 180 * 20; tick++)
            {
                var snapshot = Advance(FixedStep);
                foreach (var car in cars.Take(traffic))
                {
                    if (car.Pending) continue;
                    if (!ParkingManager.ClearOfBuildings(car.Position, car.Position, car.Yaw, car.Kind))
                        throw new InvalidOperationException($"Car {car.Id} intersects an obstacle at {elapsed:F2}s");
                    foreach (var site in signals)
                    {
                        var key = (site.Node, car.Id);
                        if (!car.Passed.Contains(site.Node)) { admitted.Remove(key); continue; }
                        if (!admitted.Add(key)) continue;
                        var stop = car.Route.Stops.First(s => s.Node == site.Node && s.Distance >= car.Distance - 2);
                        var phase = snapshot.Signals![Array.IndexOf(signals, site)];
                        if (phase != (stop.EastWest ? "east-west" : "north-south"))
                            throw new InvalidOperationException($"Car {car.Id} entered junction {site.Node} during {phase}");
                        used.Add(site.Node);
                    }
                }
            }
            if (used.Count != signals.Length) throw new InvalidOperationException("All four junctions should serve traffic");
        }
    }
}
