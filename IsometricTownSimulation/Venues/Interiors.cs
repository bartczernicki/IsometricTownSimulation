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

    internal ActivityPose? IndoorPose(Resident n)
    {
        if (n.VisitStage != "inside" || n.VehicleId.HasValue || !indoorDoors.TryGetValue(n.Node, out var room))
            return null;
        var pose = n.AtWorkstation ? "worker" : "visitor";
        if (town.Schedule.Duties.GetValueOrDefault(n.Id) is { Kind: "shopkeeper" or "daypost", Inside: true } job)
            pose = job.Pose;
        return new(room, pose, n.Position.X, n.Position.Z, n.Yaw, n.Aisle);
    }

    // A change of destination may interrupt a short visit before the person
    // sits down. Reverse from the current point instead of jumping to the door.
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
