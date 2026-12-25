using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Layouts;
using IsometricTownSimulation.Transportation.Roads;

namespace IsometricTownSimulation.Housing;

/// <summary>
/// Connects apartment entrances to the walking network and reports occupancy and lighting for each room.
/// </summary>
internal sealed class Neighborhood(TownSimulation town)
{
    /// <summary>
    /// Connects neighborhood doors to their own sidewalk blocks, keeping approaches clear of shallow parking bays.
    /// </summary>
    /// <exception cref="InvalidOperationException">A site cannot be connected to its own block.</exception>
    internal void ConnectNeighborhoodEntrances()
    {
        foreach (var site in town.Layout.Sites.Where(site => site.Id != "memorial"))
        {
            var position = new Point(site.X, site.Z);
            var outward = new Point(site.FacingX, site.FacingX == 0 ? site.FacingZ : 0);
            var vertical = Math.Abs(outward.X) > .5;
            var corner = town.Walks.Take(town.StreetCornerCount).MinBy(n => n.Position.Distance(position))!;
            var approach = vertical ? new Point(corner.Position.X,
                Math.Clamp(position.Z, town.RoadRows[0] - TownLayout.SidewalkOffset, town.RoadRows[^1] + TownLayout.SidewalkOffset)) :
                new Point(position.X, corner.Position.Z);
            var pavement = town.Walks.Take(town.StreetCornerCount).Where(n => vertical
                ? Math.Abs(n.Position.X - approach.X) < .01 : Math.Abs(n.Position.Z - approach.Z) < .01).ToArray();
            double Coordinate(Node n) => vertical ? n.Position.Z : n.Position.X;
            var coordinate = vertical ? approach.Z : approach.X;
            var before = pavement.Where(n => Coordinate(n) <= coordinate).MaxBy(Coordinate);
            var after = pavement.Where(n => Coordinate(n) >= coordinate).MinBy(Coordinate);
            if (before is null || after is null || before != after && (!before.Edges.Contains(after.Id) || before.Id / 4 == after.Id / 4))
                throw new InvalidOperationException($"{site.Id} must connect to its own sidewalk block.");
            // The shorter courts face shallow parking bays. Keep their approach points
            // in the strip between the parked vehicle and the doorstep.
            if (vertical && before != after) approach -= outward * 1.15;
            var sharedDoorstep = position.Distance(approach) < .01;
            var approachId = town.Walks.Count; town.AddWalkNode(new(approachId, approach, sharedDoorstep) { Outward = outward });
            town.ConnectWalks(before.Id, approachId); if (before != after) town.ConnectWalks(after.Id, approachId);
            if (!sharedDoorstep)
            {
                town.AddWalkNode(new(town.Walks.Count, position, true) { Outward = outward });
                town.ConnectWalks(approachId, town.Walks.Count - 1);
            }
        }
    }

    private ApartmentPose[]? apartmentState;

    /// <summary>
    /// Derives occupancy, sleeping, and lamp state from each resident’s location and current intent.
    /// </summary>
    /// <returns>A new array for this snapshot. Unchanged rooms share their immutable poses with earlier frames.</returns>
    internal ApartmentPose[] Apartments()
    {
        var brain = town.Brain;
        apartmentState ??= brain.Residents
            .Select(r => new ApartmentPose(r.HomePlaceId, r.HomeUnit, false, false, false, r.Id)).ToArray();
        // The array belongs to this snapshot. The immutable poses can be shared until an occupant changes state.
        var result = new ApartmentPose[apartmentState.Length];
        for (var index = 0; index < apartmentState.Length; index++)
        {
            var room = apartmentState[index];
            var r = brain.Residents[room.ResidentId];
            var n = town.Residents[r.Id];
            var occupied = n.Id < town.Population && n.VisitStage == "inside" &&
                town.Walks[n.Node].Position == new Point(r.Home.X, r.Home.Z);
            var sleeping = occupied && brain.GetCurrentIntent(r.Id) is { Gesture: "sleeping", ActionProgress: > .12 and < .94 };
            if (room.Occupied != occupied || room.Sleeping != sleeping)
                apartmentState[index] = room with { Occupied = occupied, Sleeping = sleeping, Lit = occupied && !sleeping };
            result[index] = apartmentState[index];
        }
        return result;
    }
}
