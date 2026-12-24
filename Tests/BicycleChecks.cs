using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Residents;
using IsometricTownSimulation.Transportation;
using IsometricTownSimulation.Transportation.Parking;
using IsometricTownSimulation.Transportation.Recovery;
using IsometricTownSimulation.Transportation.Roads;
using IsometricTownSimulation.Transportation.Vehicles;

namespace IsometricTownSimulation;

public sealed partial class TownSimulation
{
    internal void CheckBicycleRacks()
    {
        static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        Configure("traffic", 80);
        Configure("people", 300);
        var snapshot = Advance(0);
        var riders = cars.Where(c => c.Kind == "bicycle").ToArray();
        var spaces = Layout.BikeRacks.SelectMany(r => r.Spaces).ToArray();
        Check(riders.Length == 9 && riders.All(c => c.OwnerId == 80 + c.Id),
            "Maplewood's original nine bicycles retain their owners");
        Check(Layout.BikeRacks.All(r => r.Spaces.Length > 1) &&
              spaces.Select(s => s.Id).Distinct().Count() == spaces.Length && spaces.Length > riders.Length,
            "Each shared rack needs independent reservable spaces");
        Check(snapshot.Cars.Where(c => c.Kind == "bicycle").All(c => c.Active && !c.Broken &&
            spaces.Count(s => s.X == c.X && s.Z == c.Z) == 1), "Each parked bike belongs in a rack");
        Check(cars.All(c => c.CurrentBay >= 0 && Parking.CanUseBay(c, Parking.Bays[c.CurrentBay])),
            "Cars, bicycles and the tow truck must spawn only in suitable spaces");
        foreach (var bay in Parking.Bays.Where(b => b.IsBicycle))
        {
            var stand = Bicycles.BikeStand(bay);
            var join = walks[WalkDetours.NearestWalkNode(stand)];
            Check(!join.Entrance && !WalkDetours.CrossesRoad(stand, join.Position) &&
                Math.Abs(bay.Direction.X == 0 ? join.Position.X - stand.X : join.Position.Z - stand.Z) < .01,
                "Join a bicycle rack along the sidewalk, never through a building or across traffic");
        }

        // The station rail sits on the sidewalk between two corners. Heading
        // east from the rack must not send the rider west to the nearer one.
        var station = Parking.Bays[Bicycles.Racks.Single(r => r.Name == "Station").Spaces[0].Id];
        var exit = Bicycles.BikeStand(station);
        var start = WalkDetours.NearestWalkNode(exit);
        var east = WalkDetours.NearestWalkNode(new(-25.1, -25.1));
        var eastPath = FindWalkPath(start, east);
        var straight = exit.Distance(WalkPosition(east));
        Check(Bicycles.OnFirstSidewalk(exit, eastPath) &&
            Math.Abs(Bicycles.WalkDistance(station, WalkPosition(east), east) - straight) < 1e-8 &&
            Math.Abs(new TravelTimeEstimator(this).Walk(exit, WalkPosition(east), 1) - straight) < 1e-8,
            "The rider and both walk estimates should start partway along the station sidewalk");
        Check(!Bicycles.OnFirstSidewalk(exit, [start]) &&
            !Bicycles.OnFirstSidewalk(exit + new Point(0, .2), eastPath) &&
            !Bicycles.OnFirstSidewalk(exit, [start, WalkDetours.NearestWalkNode(new(-14.9, -25.1))]),
            "Keep the first corner for a turn, a non-rack approach or a street crossing");
        // Include the steelwork even when the rack is completely empty.
        // The station entrance in particular runs diagonally to its corner.
        foreach (var rack in Bicycles.Racks)
        {
            var along = new Point(Math.Sin(rack.Yaw), Math.Cos(rack.Yaw));
            var side = new Point(-along.Z, along.X);
            var center = new Point(rack.X, rack.Z) + side * 1.23;
            Point Local(Point p)
            {
                var d = p - center;
                return new(d.X * side.X + d.Z * side.Z, d.X * along.X + d.Z * along.Z);
            }
            foreach (var node in walks)
            foreach (var id in node.Edges)
                if (id > node.Id)
                    Check(!WalkDetours.SegmentRectangle(Local(node.Position), Local(walks[id].Position), .34, 3.46),
                        $"{rack.Name} rack obstructs walk {node.Id} to {id}");

            // A parked bicycle can stop just short of the exact lock. At
            // the school this used to deny the other rider any safe exit.
            var rear = Parking.Bays[rack.Spaces[0].Id];
            var front = Parking.Bays[rack.Spaces[1].Id];
            var arrival = new Route();
            arrival.Add(front.Approach);
            ParkingManager.AddParkingCurve(arrival, front.Approach, front.Position, front.Direction, true, true);
            var locked = arrival.At(arrival.Length - .05);
            var departure = new Route();
            departure.Add(rear.Position);
            ParkingManager.AddParkingCurve(departure, rear.Position, rear.Exit, rear.Direction, false, true);
            foreach (var run in departure.SweptRuns(0, departure.Length))
                Check(!Maneuvers.SweptBodiesOverlap(run, "bicycle", (locked.Position, locked.Position, locked.Yaw), "bicycle"),
                    $"A locked bicycle at {rack.Name} blocks the other rider");
        }

        // Use actual owner and vehicle IDs. Leave one rider active, then
        // reserve one, both and all nearby spaces during a single errand.
        var bike = riders[0];
        Configure("traffic", bike.Id + 1);
        Advance(0);
        var source = Parking.Bays[bike.CurrentBay];
        var target = Bicycles.Racks.First(r => r.Id != source.RackId && r.Name is "Station" or "Bookshop");
        var destination = walks[WalkDetours.NearestWalkNode(Bicycles.BikeStand(Parking.Bays[target.Spaces[0].Id]))].Position;
        var first = Bicycles.NearestBikeSpace(bike, destination)!;
        Check(first?.RackId == target.Id, "Prefer the closest free rack");
        first!.CarId = riders[1].Id;
        var second = Bicycles.NearestBikeSpace(bike, destination)!;
        Check(second?.RackId == target.Id && first != second, "A second rider can share the same rack");
        second!.CarId = riders[2].Id;
        var alternate = Bicycles.NearestBikeSpace(bike, destination);
        Check(alternate is not null && alternate.RackId != target.Id && alternate.Position.Distance(destination) <= 40,
            "A full rack should divert a cyclist to another nearby rack");
        foreach (var b in Parking.Bays.Where(b => b.IsBicycle && b.CarId < 0)) b.CarId = riders[3].Id;
        Fuel.StartJourney(bike, destination);
        Check(!bike.Trip && !bike.AwaitingBay && bike.CurrentBay == source.Id && bike.TargetBay < 0,
            "No destination rack means walking, never a fuel stop or a car bay");
        foreach (var b in Parking.Bays.Where(b => b.IsBicycle && b != source)) b.CarId = -1;

        var owner = neighbors[bike.OwnerId];
        owner.VehicleId = bike.Id;
        bike.Occupants.Add(owner.Id);
        Fuel.StartJourney(bike, destination);
        Check(bike.Trip && bike.TargetBay == first.Id && first.CarId == bike.Id &&
              source.CarId == bike.Id && bike.TripX == destination.X && bike.TripZ == destination.Z,
            "Reserve before departure and preserve the original walking destination");
        Configure("debug", "traffic");
        var markers = Advance(0).Debug!.Markers.Where(m => m.Kind == "bike-space").ToArray();
        Check(markers.Length == spaces.Length && markers.Count(m => m.Subject == $"car-{bike.Id}") == 2 &&
              markers.Any(m => m.Label.Contains("Reserved")) && markers.Any(m => m.Label.Contains("Occupied")),
            "Traffic lens must distinguish a held destination and an occupied departure space");
        Configure("traffic", 0);
        Advance(0);
        Check(Parking.Bays.Where(b => b.IsBicycle).All(b => b.CarId < 0) && !owner.VehicleId.HasValue,
            "Interrupting a bicycle trip releases the rider and both spaces");
        Configure("traffic", 80);
        Advance(0);
        Check(riders.All(c => !c.Pending && c.CurrentBay >= 0 && Parking.Bays[c.CurrentBay].IsBicycle),
            "Restored bicycles must return only to rack spaces");
        CheckBicycleQueue();
        CheckQueuedRack();
        CheckBicycleDiversion();
    }

    private void CheckBicycleQueue()
    {
        Configure("traffic", 0);
        traffic = 20;
        var rider = cars.First(c => c.Kind == "bicycle");
        var leader = cars.First(c => c.Kind == "bicycle" && c != rider);
        var sedan = cars.First(c => c.Kind == "sedan");
        // Exercise both the near-vehicle speed limit and the braking model.
        // Each rider must close the gap safely, then restart with the queue.
        foreach (var (follower, front, spacing) in new[] { (rider, leader, 2.9), (rider, sedan, 3.7), (sedan, rider, 4.5) })
        {
            follower.Pending = front.Pending = false;
            follower.Parking = front.Parking = false;
            follower.Distance = follower.Velocity = front.Velocity = follower.Yaw = front.Yaw = 0;
            follower.Position = new(0, 0);
            front.Position = new(0, 6);
            follower.Route = new();
            follower.Route.AddLine(follower.Position, new(0, 20));
            for (var step = 0; step < 200; step++)
            {
                Society.RebuildSpatialIndex();
                MoveCar(follower, FixedStep, population);
                if (Society.VehicleFootprintsOverlap(follower.Position, 0, front.Position, 0, follower.Kind, front.Kind))
                    throw new InvalidOperationException("A queued bicycle overlapped another road user");
            }
            var gap = front.Position.Z - follower.Position.Z;
            if (gap < spacing + .05 || gap > spacing + .35 || follower.Velocity > .05)
                throw new InvalidOperationException($"Wrong queue spacing for {follower.Kind} behind {front.Kind}: {gap:F2}");
            front.Position = new(0, 8);
            Society.RebuildSpatialIndex();
            MoveCar(follower, FixedStep, population);
            if (follower.Velocity <= 0) throw new InvalidOperationException("Follower did not restart when the queue moved");
            follower.Pending = front.Pending = true;
        }
    }

    private void CheckQueuedRack()
    {
        // A queue behind a fire engine reaches the Maple Court rack from
        // the next junction. The school rail is nearer the rider's work.
        Configure("traffic", 0);
        traffic = 63;
        var rider = cars[61];
        var queued = cars[62];
        var inbound = Parking.Lanes.Single(l => l.From == 18 && l.To == 17);
        var reserved = Parking.Bays.First(b => b.IsBicycle && Parking.Lanes[b.LaneId].From == 17);
        var alternate = Bicycles.Racks.Single(r => r.Name == "School and playground");
        var elm = Parking.Lanes.Single(l => l.From == 22 && l.To == 18);
        if (!Recovery.ServicePath(inbound, elm)!.Contains(reserved.LaneId) ||
            Recovery.ServicePath(inbound, elm, blockedLane: reserved.LaneId) is not { } bypass ||
            bypass.Contains(reserved.LaneId))
            throw new InvalidOperationException("A queue without a tow still needs a legal path around the blocked lane");
        rider.Pending = rider.Parking = false;
        rider.Position = new(-11.6, 64.35);
        rider.Yaw = -Math.PI / 2;
        rider.TripX = -4.4;
        rider.TripZ = 71.1;
        rider.StopTime = 31;
        Society.FollowLanes(rider, [inbound.Id, reserved.LaneId], reserved, null);
        Society.RebuildSpatialIndex();
        Parking.TryAlternateParking(rider);
        if (rider.TargetBay != reserved.Id) throw new InvalidOperationException("An open turn should keep its reservation");
        queued.Position = new(-21.65, 76.9);
        queued.Yaw = 0;
        queued.Pending = queued.Parking = false;
        queued.Trip = true;
        Society.RebuildSpatialIndex();
        elapsed += 4;
        rider.StopTime = 29;
        Parking.TryAlternateParking(rider);
        if (rider.TargetBay != reserved.Id) throw new InvalidOperationException("A short queue should keep its reservation");
        elapsed += 4;
        rider.StopTime = 33;
        Parking.TryAlternateParking(rider);
        if (rider.TargetBay < 0 || Parking.Bays[rider.TargetBay].RackId != alternate.Id ||
            Parking.Bays.Single(b => b.CarId == rider.Id).Id != rider.TargetBay || reserved.CarId != -1 ||
            !HasExitRoom(rider, rider.Route.Stops[0]))
            throw new InvalidOperationException("A sustained queue should divert the rider to the closer school rail");
    }

    private void CheckBicycleDiversion()
    {
        // The normal route to every nearby rack uses the westbound Bookshop
        // lane. A breakdown there still leaves a legal ride around the block.
        Configure("traffic", 0);
        traffic = 51;
        var rider = cars[19];
        var motor = cars[50];
        var inbound = Parking.Lanes.Single(l => l.From == 10 && l.To == 6);
        var closed = Parking.Lanes.Single(l => l.From == 6 && l.To == 5);
        var onward = Parking.Lanes.Single(l => l.From == 5 && l.To == 4);
        var target = Parking.Bays.First(b => b.IsBicycle && b.LaneId == closed.Id);
        var alternate = Parking.Bays.First(b => b.IsBicycle && b.LaneId == onward.Id);
        var destination = new Point(-6.933, -26.9);
        var line = new Point(21.65, -11.6);
        rider.Pending = rider.Parking = false;
        rider.Position = line;
        rider.Yaw = Math.PI;
        rider.TripX = destination.X;
        rider.TripZ = destination.Z;
        rider.StopTime = 14;
        Society.FollowLanes(rider, [inbound.Id, closed.Id], target, null);
        motor.Pending = false;
        motor.Broken = true;
        motor.Position = new(10.6, -21.65);
        motor.Yaw = -Math.PI / 2;
        var incident = Brain.NotifyEvent("breakdown", "Blocked Bookshop lane", 10.6, -21.65, 3600, motor.Id);
        Events.Breakdowns.Update();
        Recovery.RegisterRepair(new(motor, incident, 0, closed, onward) { Stage = RecoveryStage.Responding });
        Society.RebuildSpatialIndex();
        if (HasExitRoom(rider, rider.Route.Stops.Single()) ||
            !Parking.FindLanePath(inbound.Id, alternate.LaneId).Contains(closed.Id))
            throw new InvalidOperationException("Expected both routes to use the blocked lane");
        foreach (var bay in Parking.Bays.Where(b => b.IsBicycle && b != target)) bay.CarId = 12;
        Parking.TryAlternateParking(rider);
        if (rider.TargetBay != target.Id || target.CarId != rider.Id)
            throw new InvalidOperationException("A rider must keep the reserved rack when all alternatives are full");
        alternate.CarId = -1;
        elapsed = 120;
        Parking.TryAlternateParking(rider);
        if (rider.TargetBay != alternate.Id || alternate.CarId != rider.Id || target.CarId != -1 ||
            rider.Position != line || rider.StopTime != 14 || new Point(rider.TripX, rider.TripZ) != destination ||
            !HasExitRoom(rider, rider.Route.Stops[0]) ||
            Maneuvers.CorridorHits(rider, 0, rider.Route.Length, motor.Position, motor.Yaw, motor.Kind))
            throw new InvalidOperationException("The cyclist must detour safely, keep queue priority and finish at the same address");
        MoveCar(rider, FixedStep, population);
        if (SignalAllows(rider.Route.Stops[0]) || rider.Position != line)
            throw new InvalidOperationException("A rack diversion must still obey the red light");
        elapsed = 140;
        MoveCar(rider, FixedStep, population);
        if (rider.Distance <= 0) throw new InvalidOperationException("Rider did not leave on the first clear green");
    }
}
