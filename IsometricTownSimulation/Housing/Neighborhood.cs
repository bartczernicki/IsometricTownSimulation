using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Layouts;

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
            var (before, after) = town.FindSidewalkCorners(approach, vertical, site.Id);
            // The shorter courts face shallow parking bays. Keep their approach points
            // in the strip between the parked vehicle and the doorstep.
            if (vertical && before != after) approach -= outward * 1.15;
            var sharedDoorstep = position.Distance(approach) < .01;
            var approachId = town.Walks.Count; town.AddWalkNode(new(approachId, approach, sharedDoorstep) { Outward = outward });
            town.ConnectWalks(before, approachId);
            if (before != after) town.ConnectWalks(after, approachId);
            if (!sharedDoorstep)
            {
                town.AddWalkNode(new(town.Walks.Count, position, true) { Outward = outward });
                town.ConnectWalks(approachId, town.Walks.Count - 1);
            }
        }
    }

    private ApartmentPose?[]? apartmentState;

    /// <summary>Reads one room for the inspector or a snapshot using the resident's location and intent.</summary>
    /// <param name="id">Resident ID, also the room's index in the snapshot.</param>
    internal ApartmentPose Apartment(int id)
    {
        var brain = town.Brain;
        apartmentState ??= new ApartmentPose?[brain.Residents.Count];
        var room = apartmentState[id];
        var resident = brain.Residents[id];
        var person = town.Residents[id];
        var occupied = id < town.Population && person.VisitStage == "inside" &&
            town.Walks[person.Node].Position == new Point(resident.Home.X, resident.Home.Z);
        var sleeping = occupied && brain.GetCurrentIntent(id) is { Gesture: "sleeping", ActionProgress: > .12 and < .94 };
        if (room is not null && room.Occupied == occupied && room.Sleeping == sleeping) return room;

        room = new(resident.HomePlaceId, resident.HomeUnit, occupied, sleeping, occupied && !sleeping, id);
        apartmentState[id] = room;
        return room;
    }

    /// <summary>Captures all rooms in resident ID order for the renderer.</summary>
    /// <returns>A new array for this snapshot. Unchanged rooms share their immutable poses with earlier frames.</returns>
    internal ApartmentPose[] Apartments()
    {
        var result = new ApartmentPose[town.Residents.Count];
        for (var id = 0; id < result.Length; id++) result[id] = Apartment(id);
        return result;
    }
}
