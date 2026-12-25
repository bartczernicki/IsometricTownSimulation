using IsometricTownSimulation.Activities;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Residents;

namespace IsometricTownSimulation.Venues;

/// <summary>
/// Connects indoor destinations to entrances and guides residents between the door and their stations.
/// </summary>
internal sealed class Interiors(TownSimulation town)
{
    // The navigation graph ends just inside each door. Keep that authoritative
    // coordinate for perception and planning, and send progress along the local
    // aisle to the renderer. Opening a cutaway never starts or finishes a visit.
    private readonly Dictionary<int, string> indoorDoors = [];

    /// <summary>Maps indoor activity sites to their walking entrances and renderer room identifiers.</summary>
    /// <param name="brain">Decision model supplying each site’s coordinates and place ID.</param>
    /// <exception cref="InvalidOperationException">A site has no matching entrance or matches more than one.</exception>
    internal void IndexIndoorDoors(IntelligenceWorld brain)
    {
        foreach (var key in new[] { "barber", "pharmacy", "bakery", "hardware", "books", "post",
            "police", "theater", "diner", "gas", "station", "school", "market", "library", "cooperative" })
        {
            var site = brain.Site(key);
            var door = town.Walks.Single(w => w.Entrance && w.Position.Distance(new(site.X, site.Z)) < .01);
            indoorDoors.Add(door.Id, "room/" + site.PlaceId);
        }
    }

    /// <summary>Selects the visible role and aisle progress for a resident inside an indexed room.</summary>
    /// <param name="n">Resident whose location, workstation, and duty determine the pose.</param>
    /// <returns>The room pose, or <see langword="null"/> if the resident is outside, riding, or in an unindexed room.</returns>
    internal ActivityPose? IndoorPose(Resident n)
    {
        if (n.VisitStage != "inside" || n.VehicleId.HasValue || !indoorDoors.TryGetValue(n.Node, out var room))
            return null;
        var pose = n.AtWorkstation ? "worker" : "visitor";
        if (town.Schedule.Duties.GetValueOrDefault(n.Id) is { Kind: "shopkeeper" or "daypost", Inside: true } job)
            pose = job.Pose;
        return new(room, pose, n.Position.X, n.Position.Z, n.Yaw, n.Aisle);
    }

    /// <summary>
    /// Advances aisle progress without moving the resident’s navigation point away from the entrance.
    /// An interrupted visit reverses from the current position.
    /// </summary>
    /// <param name="n">Resident whose aisle progress and workstation state are updated.</param>
    /// <param name="intent">Activity that determines whether the resident is working or visiting.</param>
    /// <param name="leaving">Whether to move back toward the door.</param>
    /// <param name="dt">Elapsed simulation seconds for this step.</param>
    /// <returns>True while the resident is beyond the doorway. False at the door or in an unindexed room.</returns>
    internal bool WalkInterior(Resident n, AgentIntent intent, bool leaving, double dt)
    {
        if (!indoorDoors.ContainsKey(n.Node)) return false;
        if (n.Aisle == 0)
            n.AtWorkstation = (intent.Activity is "work" or "daypost" or "shopkeeper" || intent.AffordanceId?.StartsWith("shift-", StringComparison.Ordinal) == true)
                && town.Brain.Residents[n.Id].Appearance!.Category != "child";
        n.Aisle = Math.Clamp(n.Aisle + dt * (leaving ? -.35 : .27), 0, 1);
        if (n.Aisle is > 0 and < 1)
            n.State = leaving ? "Returning to the door" : "Walking inside";
        else if (n.Aisle >= 1 && n.State == "Inside the shop")
            n.State = n.AtWorkstation ? "Working inside" : intent.Narrative;
        return n.Aisle > 0;
    }
}
