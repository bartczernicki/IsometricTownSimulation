using Americana.Simulation;

public static class TrafficChecks
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    public static void Run()
    {
        var town = new TownSimulation(1946, true);
        var layout = town.Layout;
        TownSimulation.CheckRouteSamples();
        TownSimulation.CheckBodyProjections();
        town.CheckSharedPaths();
        town.CheckDetourAtCrossing();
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
            var center = new TownSimulation.Point(car.X, car.Z);
            Check(TownSimulation.ClearOfBuildings(center, center, car.Yaw, "sedan"), $"Scenery car {car.Id} clips a building");
        }
        foreach (var bay in layout.ParkingBays)
        {
            var center = new TownSimulation.Point(bay.X, bay.Z);
            Check(TownSimulation.ClearOfBuildings(center, center, bay.Yaw, "delivery"), $"Parking bay {bay.Id} intersects a wall");
        }
        town.CheckParkingPaths();
        town.CheckDistrictConnections();
        town.Configure("people", 300);
        town.Configure("traffic", 80);
        Check(town.Advance(0).Cars.Count(c => c.Active) == 80, "All vehicles fit when fully populated");
        town.CheckWalkingClearance();
        town.CheckSignalTraffic();
        new TownSimulation(1946, true).CheckClockTraffic();
        Console.WriteLine($"PASS · {layout.ParkingBays.Length} bays including two pumps, clear entry and exit paths, two working signals.");
    }
}

namespace Americana.Simulation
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
                var a = VehicleHull(default, 0, kindA);
                var edge = a.Width + VehicleHull(default, 0, kindB).Width + .05;
                foreach (var x in new[] { 0, Math.BitDecrement(edge), edge, Math.BitIncrement(edge), 3.5, 8 })
                {
                    var p = new Point(x, 0);
                    var b = VehicleHull(p, yaw, kindB);
                    if (VehicleFootprintsOverlap(default, 0, p, yaw, kindA, kindB) != Reference(a, b, default, default))
                        throw new InvalidOperationException("Vehicle overlap changed at a clearance boundary");
                    foreach (var travel in new[] { default(Point), new Point(1, 2), new Point(-2, 3) })
                    {
                        var end = p + travel;
                        var motion = new Point(3, 1);
                        if (SweptBodiesOverlap((default, motion, 0), kindA, (p, end, yaw), kindB) != Reference(a, b, motion, end - p))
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
            foreach (var lane in lanes)
            {
                var legal = lanes.Where(next => next.From == lane.To && next.To != lane.From);
                var loop = FindLanePath(lane.Id, lane.Id);
                if (!legal.SequenceEqual(laneSuccessors[lane.Id]) || loop.Count < 3 || loop[0] != lane.Id ||
                    loop[1] != legal.First().Id || loop[^1] != lane.Id)
                    throw new InvalidOperationException("Lane order or legal return circuit changed");
            }
            lanePaths.Clear();
            var route = FindPath(walks, 0, 15);
            var first = new Neighbor { Path = new ArraySegment<int>(route).Slice(1) };
            var second = new Neighbor { Path = new ArraySegment<int>(FindPath(walks, 0, 15)).Slice(1) };
            first.Path = first.Path.Slice(1);
            if (first.Path.Array != second.Path.Array || !first.Path.SequenceEqual(route.Skip(2)) ||
                !second.Path.SequenceEqual(route.Skip(1)) || string.Join(",", first.Path) != string.Join(",", route.Skip(2)))
                throw new InvalidOperationException("Shared routes need independent remaining waypoints and diagnostics");
        }

        internal void CheckWalkingClearance()
        {
            RebuildSpatialIndex();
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
                    var hull = VehicleHull(car.Position, car.Yaw, car.Kind);
                    var delta = next - hull.Center;
                    return Math.Abs(delta.X * hull.Forward.X + delta.Z * hull.Forward.Z) < hull.Length + .15 &&
                        Math.Abs(delta.X * hull.Side.X + delta.Z * hull.Side.Z) < hull.Width + .15;
                });
                if (VehicleBlocksStep(origin, next, except) != expected)
                    throw new InvalidOperationException($"Vehicle blocked-step query disagrees with full footprint scan at ({next.X}, {next.Z})");
            }
        }

        internal void CheckDistrictConnections()
        {
            // All four previous end-of-road intersections now lead to the
            // new street. Check both directions, including every turn back.
            var lastRow = streets.Count - RoadX.Length;
            var extension = lanes.Where(l => l.From >= lastRow || l.To >= lastRow).ToArray();
            if (extension.Length != 2 * (RoadX.Length + RoadX.Length - 1))
                throw new InvalidOperationException("The new street row needs two-way links at every existing avenue");
            var downtown = lanes.First(l => l.From == 0 && l.To == 1);
            foreach (var lane in extension)
            {
                var approach = FindLanePath(downtown.Id, lane.Id);
                var departure = FindLanePath(lane.Id, downtown.Id);
                if (approach[^1] != lane.Id || departure[^1] != downtown.Id)
                    throw new InvalidOperationException("An extension lane cannot be reached and left");
            }
            lanePaths.Clear();

            foreach (var id in new[] { "tavern", "press" })
            {
                var site = Layout.Sites.Single(s => s.Id == id);
                var door = walks.Single(w => w.Entrance && w.Position == new Point(site.X, site.Z));
                var path = FindPath(walks, 0, door.Id);
                var crossed = path.Zip(path.Skip(1)).Any(edge =>
                    edge.First < StreetCornerCount && edge.Second < StreetCornerCount &&
                    edge.First / 4 == edge.Second / 4 && streets[edge.First / 4].Position.Z == RoadZ[^2] &&
                    walks[edge.First].Position.Z < RoadZ[^2] && walks[edge.Second].Position.Z > RoadZ[^2]);
                if (!crossed || door.Outward != new Point(0, 1) ||
                    Math.Abs(door.Position.Z - (RoadZ[^1] - TownLayout.SidewalkOffset)) > .001)
                    throw new InvalidOperationException($"{id} needs a connected doorway and a legal crossing from downtown");
            }
            if (!parkingBays.Any(b => b.Position.Z > RoadZ[^1]))
                throw new InvalidOperationException("The new street lacks parking for arriving drivers");
        }

        internal void CheckParkingPaths()
        {
            string[] bodies = ["delivery", "sedan"];
            foreach (var bay in parkingBays)
            {
                var lane = lanes[bay.LaneId];
                foreach (var kind in bodies)
                    if (walks.Any(w => PointInsideVehicle(w.Position, bay.Position, bay.Yaw, kind)))
                        throw new InvalidOperationException($"A parked {kind} at {bay.Id} blocks a walking waypoint");
                if (!bay.IsService)
                {
                    var stand = VehicleDoorStand(new Car { Position = bay.Position, Yaw = bay.Yaw, CurrentBay = bay.Id });
                    if (CrossesRoad(stand, walks[NearestWalkNode(stand)].Position))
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
                AddParkingCurve(path, bay.Approach, bay.Position, bay.Direction, true);
                AddParkingCurve(path, bay.Position, bay.Exit, bay.Direction, false);
                var adjacent = parkingBays.Where(other => other != bay && other.Position.Distance(bay.Position) < 14).ToArray();
                foreach (var run in path.SweptRuns(0, path.Length))
                foreach (var kind in bodies)
                {
                    if (!ClearOfBuildings(run.A, run.B, run.Yaw, kind))
                        throw new InvalidOperationException($"{kind} clips an obstacle entering or leaving bay {bay.Id}");
                    foreach (var other in adjacent)
                    foreach (var parked in bodies)
                        if (SweptBodiesOverlap(run, kind, (other.Position, other.Position, other.Yaw), parked))
                            throw new InvalidOperationException($"{kind} at {bay.Id} is blocked by {parked} at {other.Id}");
                    foreach (var prop in TownLayout.ParkedScenery)
                    {
                        var position = new Point(prop.X, prop.Z);
                        if (SweptBodiesOverlap(run, kind, (position, position, prop.Yaw), "sedan"))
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
            if (brokenVehicles.Count == 0) return false;
            var car = cars[id];
            if (car.Broken) return brokenVehicles.Contains(id);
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
                if (CorridorHits(car, car.Distance, end, other.Position, other.Yaw, other.Kind) &&
                    BreakdownInPath(other.Id, checkedCars)) return true;
            }
            return false;
        }

        internal void CheckClockTraffic()
        {
            Configure("people", 300);
            Configure("traffic", 80);
            Configure("dayCycle", true);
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
                        throw new InvalidOperationException($"Car {c.Id} stuck at {c.X:F2}, {c.Z:F2} at {hour:F2}h ({c.Status}), including {blocked[c.Id]:F1}s in a breakdown queue");
                }
                foreach (var n in snapshot.Neighbors)
                {
                    crossed |= n.Active && n.Z >= frontage && n.State == "crossing";
                    foot[n.Id] = n.State is "Waiting to cross" or "Waiting for a vehicle to clear" or "Waiting for a vehicle to clear the doorway"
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
                if (elapsed > 900) throw new InvalidOperationException("The moving clock did not complete a day");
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

        internal void CheckDetourAtCrossing()
        {
            // A driver almost back at the curb is sent home across the street.
            var start = walks[16].Position - new Point(0, .06);
            var n = new Neighbor
            {
                Node = 16, Position = start, Pace = 1, Path = new ArraySegment<int>([19]),
                Detour = [walks[16].Position], DetourGoal = walks[16].Position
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
                    if (!ClearOfBuildings(car.Position, car.Position, car.Yaw, car.Kind))
                        throw new InvalidOperationException($"Car {car.Id} intersects an obstacle at {elapsed:F2}s");
                    foreach (var site in signals)
                    {
                        var key = (site.Node, car.Id);
                        if (!car.Passed.Contains(site.Node)) { admitted.Remove(key); continue; }
                        if (!admitted.Add(key)) continue;
                        var stop = car.Route.Stops.First(s => s.Node == site.Node && s.Distance >= car.Distance - 2);
                        var phase = snapshot.Signals![site.Node - 9];
                        if (phase != (stop.EastWest ? "east-west" : "north-south"))
                            throw new InvalidOperationException($"Car {car.Id} entered junction {site.Node} during {phase}");
                        used.Add(site.Node);
                    }
                }
            }
            if (used.Count != 2) throw new InvalidOperationException("Both junctions should serve traffic");
        }
    }
}
