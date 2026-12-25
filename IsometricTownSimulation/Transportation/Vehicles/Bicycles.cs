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

    /// <summary>Checks a proposed car pullout against racks on the same curb and around nearby corners.</summary>
    /// <param name="lane">The lane that would serve the parking bay.</param>
    /// <param name="position">The point on the street centerline before applying the curb offset.</param>
    /// <returns><see langword="true"/> if building a bay here would take space reserved for a rack.</returns>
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

    /// <summary>
    /// Creates two parking spaces per rack and maps each rider's standing position
    /// to a sidewalk node on the same side of the road.
    /// </summary>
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

    /// <summary>Projects a bicycle space onto the adjacent sidewalk for locking or collecting the bicycle.</summary>
    /// <param name="bay">The bicycle bay and its facing direction.</param>
    /// <returns>The rider's standing position beside the rack.</returns>
    internal static Point BikeStand(ParkingBay bay) => bay.Position +
        new Point(bay.Direction.Z, -bay.Direction.X) * (RackOffset - TownLayout.SidewalkOffset);

    /// <summary>Compares a direct walk with the walking needed to retrieve a bicycle and leave it at another rack.</summary>
    /// <param name="id">The vehicle ID to check.</param>
    /// <param name="x">The destination's X coordinate.</param>
    /// <param name="z">The destination's Z coordinate.</param>
    /// <returns>
    /// <see langword="true"/> if the bicycle lacks a starting bay or no available destination
    /// space would reduce walking. Other vehicle types return <see langword="false"/>.
    /// </returns>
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

    /// <summary>
    /// Checks whether a rider can join the first sidewalk segment partway along it
    /// without skipping a crossing or cutting through a lot.
    /// </summary>
    /// <param name="stand">The rider's position on the sidewalk beside the rack.</param>
    /// <param name="path">Walking node IDs in traversal order.</param>
    /// <returns><see langword="true"/> if the next node is reachable directly along the first sidewalk without cutting through a lot.</returns>
    internal bool OnFirstSidewalk(Point stand, ReadOnlySpan<int> path)
    {
        if (path.Length < 2 || !bikeApproaches.TryGetValue(stand, out var corner) || path[0] != corner) return false;
        var from = town.WalkPosition(corner);
        var next = town.WalkPosition(path[1]);
        return from.Distance(stand) + stand.Distance(next) <= from.Distance(next) + 1e-8 &&
            !town.WalkDetours.CrossesRoad(from, next) && !WalkDetours.CutsThroughLot(stand, next);
    }

    /// <summary>
    /// Measures the final walk from a bicycle space along the sidewalk network.
    /// A rack across the street can require a longer walk than the next rack on the same side.
    /// </summary>
    /// <param name="bay">The candidate bicycle space.</param>
    /// <param name="destination">The final position to reach on foot.</param>
    /// <param name="goal">The walking node ID serving the destination.</param>
    /// <returns>Walking distance in meters, including both connections to the sidewalk graph.</returns>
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

    /// <summary>
    /// Chooses a clear space at another rack, preferring the original home bay
    /// on a return commute and otherwise minimizing the remaining walk.
    /// </summary>
    /// <param name="car">The bicycle whose current rack and commute determine eligibility.</param>
    /// <param name="destination">The rider's final destination.</param>
    /// <returns>The best eligible space within 40 meters of the destination, or <see langword="null"/> if none is available.</returns>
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

    /// <summary>
    /// Adds ownership and rack availability to a bicycle inspection, preferring the reserved destination rack.
    /// </summary>
    /// <param name="car">Bicycle whose trip and rack assignments are being inspected.</param>
    /// <param name="report">Owner’s vehicle report to enrich.</param>
    /// <returns>The bicycle report with the current status and any available rack details.</returns>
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
