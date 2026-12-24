using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Layouts;
using IsometricTownSimulation.Residents;
using IsometricTownSimulation.Transportation.Commuting;
using IsometricTownSimulation.Transportation.Parking;
using IsometricTownSimulation.Transportation.Roads;

namespace IsometricTownSimulation.Transportation.Vehicles;

/// <summary>
/// Builds the bike racks and coordinates bicycle parking, route choices, and rider status.
/// </summary>
internal sealed class Bicycles(TownSimulation town)
{
    // A steel rail serves two bicycles end to end. Each rider can pull out
    // independently. Keep the walking strip between the rack and the road.
    private const double RackOffset = 6.15, HalfRackPitch = 1.9;
    private BikeRack[] bikeRacks = [];
    private readonly Dictionary<Point, int> bikeApproaches = [];

    internal BikeRack[] Racks => bikeRacks;
    internal IReadOnlyDictionary<Point, int> Approaches => bikeApproaches;

    internal bool ReservedForRack(Lane lane, Point position)
    {
        foreach (var plan in TownLayout.RackPlans)
        {
            if (lane.From == plan.From && lane.To == plan.To &&
                Math.Abs((lane.Direction.X == 0 ? position.Z : position.X) - plan.Center) < HalfRackPitch + 4.7)
                return true;
            // A rack near a corner also replaces the perpendicular pullout
            // around that corner. Do not regenerate it in the freed strip.
            if (lane.To == plan.From || lane.From == plan.To)
            {
                var origin = town.Streets[plan.From].Position;
                var direction = (town.Streets[plan.To].Position - origin).Normalized;
                var curb = direction.X == 0 ? new Point(origin.X, plan.Center) : new Point(plan.Center, origin.Z);
                var rack = curb + new Point(-direction.Z, direction.X) * RackOffset;
                var pullout = position + new Point(-lane.Direction.Z, lane.Direction.X) * 6.6;
                if (pullout.Distance(rack) < HalfRackPitch + 4.7) return true;
            }
        }
        return false;
    }

    internal void BuildBikeRacks()
    {
        var rackPlans = TownLayout.RackPlans;
        bikeRacks = new BikeRack[rackPlans.Length];
        for (var i = 0; i < rackPlans.Length; i++)
        {
            var plan = rackPlans[i];
            var lane = town.Parking.Lanes.Single(l => l.From == plan.From && l.To == plan.To);
            var origin = town.Streets[lane.From].Position;
            var forward = lane.Direction;
            var curb = forward.X == 0 ? new Point(origin.X, plan.Center) : new Point(plan.Center, origin.Z);
            var center = curb + new Point(-forward.Z, forward.X) * RackOffset;
            BikeSpace AddSpace(double along)
            {
                var position = center + forward * along;
                var bay = new ParkingBay(town.Parking.Bays.Count, lane.Id, position, forward, RackOffset, false, i);
                town.Parking.AddBicycleBay(bay);
                // Join the graph along the sidewalk. A door behind the rack
                // (or on the far side of the diner) can be closer in a straight
                // line, but using it would walk through the rail or a wall.
                var stand = BikeStand(bay);
                bikeApproaches[stand] = town.Walks.Where(w => !w.Entrance &&
                        Math.Abs(forward.X == 0 ? w.Position.X - stand.X : w.Position.Z - stand.Z) < .01 &&
                        !town.WalkDetours.CrossesRoad(stand, w.Position))
                    .MinBy(w => w.Position.Distance(stand))!.Id;
                return new(bay.Id, position.X, position.Z);
            }
            bikeRacks[i] = new(i, plan.Name, center.X, center.Z, Math.Atan2(forward.X, forward.Z),
                [AddSpace(-HalfRackPitch), AddSpace(HalfRackPitch)]);
        }
    }

    internal static Point BikeStand(ParkingBay bay) => bay.Position +
        new Point(bay.Direction.Z, -bay.Direction.X) * (RackOffset - TownLayout.SidewalkOffset);

    // Owner and bicycle never teleport to one another. Skip the round trip
    // to unlock a remote bicycle when it would be shorter to walk the errand.
    internal bool BicycleUnhelpful(int id, double x, double z)
    {
        var car = town.Cars[id];
        if (car.Kind != "bicycle") return false;
        if (car.CurrentBay < 0) return true;
        var owner = town.Residents[car.OwnerId].Position;
        var destination = new Point(x, z);
        var budget = owner.Distance(destination) - owner.Distance(BikeStand(town.Parking.Bays[car.CurrentBay]));
        if (budget <= 0) return true;
        foreach (var rack in bikeRacks)
        {
            if (rack.Id == town.Parking.Bays[car.CurrentBay].RackId) continue;
            foreach (var space in rack.Spaces)
            {
                var bay = town.Parking.Bays[space.Id];
                if (bay.CarId < 0 && bay.Position.Distance(destination) < Math.Min(budget, 40)) return false;
            }
        }
        return true;
    }

    // A rider already on the first sidewalk segment need not walk back to
    // the nearest corner and retrace it. Never skip a crossing or cut a lot.
    internal bool OnFirstSidewalk(Point stand, ReadOnlySpan<int> path)
    {
        if (path.Length < 2 || !bikeApproaches.TryGetValue(stand, out var corner) || path[0] != corner) return false;
        var from = town.WalkPosition(corner);
        var next = town.WalkPosition(path[1]);
        return from.Distance(stand) + stand.Distance(next) <= from.Distance(next) + 1e-8 &&
            !town.WalkDetours.CrossesRoad(from, next) && !WalkDetours.CutsThroughLot(stand, next);
    }

    // Rank the remaining walk, including crossings. A rack across a wide
    // street can be much farther on foot than the next one on the same side.
    internal double WalkDistance(ParkingBay bay, Point destination, int goal)
    {
        var stand = BikeStand(bay);
        var start = town.WalkDetours.NearestWalkNode(stand);
        var path = town.FindWalkPath(start, goal);
        var first = OnFirstSidewalk(stand, path) ? 1 : 0;
        var distance = stand.Distance(town.WalkPosition(path[first])) + destination.Distance(town.WalkPosition(goal));
        for (var i = first + 1; i < path.Length; i++)
            distance += town.Walks[path[i - 1]].Position.Distance(town.Walks[path[i]].Position);
        return distance;
    }

    internal ParkingBay? NearestBikeSpace(Car car, Point destination)
    {
        // A rider who left a suitable space near home this morning tries it
        // first. This keeps riders with a choice of two racks from filling the
        // only rail accessible to a neighbor living farther down the block.
        var preferred = town.Homes.Households[car.OwnerId].Commute is { Phase: CommutePhase.Returning } trip ? trip.HomeBay : -1;
        var goal = town.WalkDetours.NearestWalkNode(destination);
        var best = double.PositiveInfinity;
        ParkingBay? result = null;
        foreach (var rack in bikeRacks)
        {
            if (car.CurrentBay >= 0 && rack.Id == town.Parking.Bays[car.CurrentBay].RackId) continue;
            foreach (var space in rack.Spaces)
            {
                var bay = town.Parking.Bays[space.Id];
                if (!town.Parking.CanUseBay(car, bay) || bay.CarId >= 0 || bay.Position.Distance(destination) > 40) continue;
                var distance = WalkDistance(bay, destination, goal);
                if (bay.Id != preferred && distance >= best || town.Cars.Take(town.Traffic).Any(c => c != car && !c.Pending &&
                    Society.VehicleFootprintsOverlap(bay.Position, bay.Yaw, c.Position, c.Yaw, car.Kind, c.Kind))) continue;
                if (bay.Id == preferred) return bay;
                best = distance;
                result = bay;
            }
        }
        return result;
    }

    internal string BikeStatus(Car car)
    {
        if (car.CurrentBay < 0) return "Away from the rack";
        var rack = bikeRacks[town.Parking.Bays[car.CurrentBay].RackId];
        return car.Occupants.Count > 0 ? "Locking the bicycle" : car.Boarding > 0 ? "Unlocking the bicycle" : rack.LockedStatus;
    }

    internal InspectorReport BikeReport(Car car, InspectorReport report)
    {
        var target = car.TargetBay >= 0 ? car.TargetBay : car.CurrentBay;
        var rack = target >= 0 ? bikeRacks[town.Parking.Bays[target].RackId] : null;
        return report with
        {
            Name = $"{town.Residents[car.OwnerId].Name}’s bicycle",
            Behavior = car.Status,
            StoryReason = rack is null ? report.StoryReason : car.Trip
                ? $"A space is reserved at the {rack.Name} rack. The rest of the trip is on foot."
                : $"The {rack.Name} rack has {rack.Spaces.Count(s => town.Parking.Bays[s.Id].CarId < 0)} of {rack.Spaces.Length} spaces free."
        };
    }
}
