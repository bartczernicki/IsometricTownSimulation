using IsometricTownSimulation.Geometry;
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
    }
}
