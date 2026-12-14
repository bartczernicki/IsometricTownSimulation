using Americana.Simulation.Intelligence;

namespace Americana.Simulation;

public sealed record BikeSpace(int Id, double X, double Z);
public sealed record BikeRack(int Id, string Name, double X, double Z, double Yaw, BikeSpace[] Spaces)
{
    internal string LockedStatus { get; } = $"Locked at the {Name} rack";
}

public sealed partial record TownLayout
{
    public BikeRack[] BikeRacks { get; init; } = [];
}

public sealed partial class TownSimulation
{
    // A steel rail serves two bicycles end to end. Each rider can pull out
    // independently. Keep the walking strip between the rack and the road.
    private const double RackOffset = 6.15, HalfRackPitch = 1.9;
    private sealed record RackPlan(string Name, int From, int To, double Center);
    // Center is the coordinate along the street, not a generated bay ID.
    private static readonly RackPlan[] rackPlans =
    [
        new("Station", 5, 4, -36.6),
        new("Bookshop", 6, 5, -2.5),
        new("Main Street shops", 5, 9, 2.75),
        new("Diner", 9, 10, -4.3),
        new("School and playground", 21, 17, 75.5),
        new("Maple Court", 17, 21, 79.8),
        new("Elm Court", 22, 18, 79.8),
        new("North Elm Court", 27, 23, 100)
    ];
    private BikeRack[] bikeRacks = [];
    private readonly Dictionary<Point, int> bikeApproaches = [];

    private bool ReservedForRack(Lane lane, Point position)
    {
        foreach (var plan in rackPlans)
        {
            if (lane.From == plan.From && lane.To == plan.To &&
                Math.Abs((lane.Direction.X == 0 ? position.Z : position.X) - plan.Center) < HalfRackPitch + 4.7)
                return true;
            // A rack near a corner also replaces the perpendicular pullout
            // around that corner. Do not regenerate it in the freed strip.
            if (lane.To == plan.From || lane.From == plan.To)
            {
                var origin = streets[plan.From].Position;
                var direction = (streets[plan.To].Position - origin).Normalized;
                var curb = direction.X == 0 ? new Point(origin.X, plan.Center) : new Point(plan.Center, origin.Z);
                var rack = curb + new Point(-direction.Z, direction.X) * RackOffset;
                var pullout = position + new Point(-lane.Direction.Z, lane.Direction.X) * 6.6;
                if (pullout.Distance(rack) < HalfRackPitch + 4.7) return true;
            }
        }
        return false;
    }

    private void BuildBikeRacks()
    {
        bikeRacks = new BikeRack[rackPlans.Length];
        for (var i = 0; i < rackPlans.Length; i++)
        {
            var plan = rackPlans[i];
            var lane = lanes.Single(l => l.From == plan.From && l.To == plan.To);
            var origin = streets[lane.From].Position;
            var forward = lane.Direction;
            var curb = forward.X == 0 ? new Point(origin.X, plan.Center) : new Point(plan.Center, origin.Z);
            var center = curb + new Point(-forward.Z, forward.X) * RackOffset;
            BikeSpace AddSpace(double along)
            {
                var position = center + forward * along;
                var bay = new ParkingBay(parkingBays.Count, lane.Id, position, forward, RackOffset, false, i);
                parkingBays.Add(bay);
                // Join the graph along the sidewalk. A door behind the rack
                // (or on the far side of the diner) can be closer in a straight
                // line, but using it would walk through the rail or a wall.
                var stand = BikeStand(bay);
                bikeApproaches[stand] = walks.Where(w => !w.Entrance &&
                        Math.Abs(forward.X == 0 ? w.Position.X - stand.X : w.Position.Z - stand.Z) < .01 &&
                        !CrossesRoad(stand, w.Position))
                    .MinBy(w => w.Position.Distance(stand))!.Id;
                return new(bay.Id, position.X, position.Z);
            }
            bikeRacks[i] = new(i, plan.Name, center.X, center.Z, Math.Atan2(forward.X, forward.Z),
                [AddSpace(-HalfRackPitch), AddSpace(HalfRackPitch)]);
        }
    }

    private static Point BikeStand(ParkingBay bay) => bay.Position +
        new Point(bay.Direction.Z, -bay.Direction.X) * (RackOffset - TownLayout.SidewalkOffset);

    // Owner and bicycle never teleport to one another. Skip the round trip
    // to unlock a remote bicycle when it would be shorter to walk the errand.
    private bool BicycleUnhelpful(int id, double x, double z)
    {
        var car = cars[id];
        if (car.Kind != "bicycle") return false;
        if (car.CurrentBay < 0) return true;
        var owner = neighbors[car.OwnerId].Position;
        var destination = new Point(x, z);
        var budget = owner.Distance(destination) - owner.Distance(BikeStand(parkingBays[car.CurrentBay]));
        if (budget <= 0) return true;
        foreach (var rack in bikeRacks)
        {
            if (rack.Id == parkingBays[car.CurrentBay].RackId) continue;
            foreach (var space in rack.Spaces)
            {
                var bay = parkingBays[space.Id];
                if (bay.CarId < 0 && bay.Position.Distance(destination) < Math.Min(budget, 40)) return false;
            }
        }
        return true;
    }

    // Rank the remaining walk, including crossings. A rack across a wide
    // street can be much farther on foot than the next one on the same side.
    private ParkingBay? NearestBikeSpace(Car car, Point destination)
    {
        // A rider who left a suitable space near home this morning tries it
        // first. This keeps riders with a choice of two racks from filling the
        // only rail accessible to a neighbor living farther down the block.
        var preferred = homes[car.OwnerId].Commute is { Phase: CommutePhase.Returning } trip ? trip.HomeBay : -1;
        var goal = NearestWalkNode(destination);
        var best = double.PositiveInfinity;
        ParkingBay? result = null;
        foreach (var rack in bikeRacks)
        {
            if (car.CurrentBay >= 0 && rack.Id == parkingBays[car.CurrentBay].RackId) continue;
            foreach (var space in rack.Spaces)
            {
                var bay = parkingBays[space.Id];
                if (!CanUseBay(car, bay) || bay.CarId >= 0 || bay.Position.Distance(destination) > 40) continue;
                var stand = BikeStand(bay);
                var start = NearestWalkNode(stand);
                var path = FindPath(walks, start, goal);
                var distance = stand.Distance(walks[start].Position) + destination.Distance(walks[goal].Position);
                for (var i = 1; i < path.Length; i++)
                    distance += walks[path[i - 1]].Position.Distance(walks[path[i]].Position);
                if (bay.Id != preferred && distance >= best || cars.Take(traffic).Any(c => c != car && !c.Pending &&
                    VehicleFootprintsOverlap(bay.Position, bay.Yaw, c.Position, c.Yaw, car.Kind, c.Kind))) continue;
                if (bay.Id == preferred) return bay;
                best = distance;
                result = bay;
            }
        }
        return result;
    }

    private string BikeStatus(Car car)
    {
        if (car.CurrentBay < 0) return "Away from the rack";
        var rack = bikeRacks[parkingBays[car.CurrentBay].RackId];
        return car.Occupants.Count > 0 ? "Locking the bicycle" : car.Boarding > 0 ? "Unlocking the bicycle" : rack.LockedStatus;
    }

    private InspectorReport BikeReport(Car car, InspectorReport report)
    {
        var target = car.TargetBay >= 0 ? car.TargetBay : car.CurrentBay;
        var rack = target >= 0 ? bikeRacks[parkingBays[target].RackId] : null;
        return report with
        {
            Name = $"{neighbors[car.OwnerId].Name}’s bicycle",
            Behavior = car.Status,
            StoryReason = rack is null ? report.StoryReason : car.Trip
                ? $"A space is reserved at the {rack.Name} rack. The rest of the trip is on foot."
                : $"The {rack.Name} rack has {rack.Spaces.Count(s => parkingBays[s.Id].CarId < 0)} of {rack.Spaces.Length} spaces free."
        };
    }
}
