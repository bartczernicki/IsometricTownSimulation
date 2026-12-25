using IsometricTownSimulation.Events.Scheduled;
using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Layouts;
using IsometricTownSimulation.Venues;
using static IsometricTownSimulation.TownSimulation;

namespace IsometricTownSimulation.Activities;

/// <summary>
/// Connects activity stations to the walking network and supplies poses and opening hours for snapshots.
/// </summary>
internal sealed class ActivityLocations(TownSimulation town)
{
    private readonly Dictionary<string, int> activityApproaches = new(StringComparer.Ordinal);

    internal IReadOnlyDictionary<string, int> Approaches => activityApproaches;

    /// <summary>
    /// Connects the gardens, playground, seating, and station to the walking graph.
    /// Indexes the final approach node for each reservable activity slot.
    /// </summary>
    internal void ConnectActivityPaths()
    {
        int Existing(double x, double z) => town.Walks.Single(w => w.Position.Distance(new(x, z)) < .01).Id;
        int Branch(int from, double x, double z)
        {
            var id = town.Walks.Count;
            town.AddWalkNode(new(id, new(x, z)));
            town.ConnectWalks(from, id);
            return id;
        }

        // Maple Court's plot opens onto Ott’s Bar street. Only the paved
        // center aisle is walkable between the raised vegetable beds.
        var gardens = Branch(Existing(-25.1, 84.9), -33.25, 84.9);
        town.ConnectWalks(Existing(-41.9, 84.9), gardens);
        var tomatoes = Branch(gardens, VictoryGarden.TomatoRow.X, VictoryGarden.TomatoRow.Z);
        Branch(tomatoes, VictoryGarden.CabbageRow.X, VictoryGarden.CabbageRow.Z);

        var gate = Existing(4.4, 71.1);
        var corner = Existing(RoadColumns[2] - TownLayout.SidewalkOffset, 71.1);
        // Approach the plaque from either sidewalk direction. Its original
        // visit point stays on the pavement, apart from the raised plinth.
        var memorial = TownLayout.CompactSites.Single(s => s.Id == "memorial");
        town.ConnectWalks(Branch(gate, memorial.X, memorial.Z), corner);
        var playAisle = Branch(gate, 4.45, 73.15);
        var lawn = Branch(playAisle, 6.75, 73.1);
        var sandboxAisle = Branch(playAisle, 4.45, 76.8);
        // Walk straight off the chute before turning past its handrail.
        Branch(sandboxAisle, 5.45, 76.8);
        var dinerSidewalk = Existing(-.5, 37.9);
        var westSidewalk = Existing(-14.9, 37.9);
        var parkAisles = new Dictionary<string, int>
        {
            ["bench-0"] = Branch(Existing(-12, 4), -8.8, 6),
            ["bench-1"] = Branch(Existing(12, 4), 9.4, 7), ["bench-2"] = Existing(7.5, -7),
            ["bench-3"] = Existing(-12, 12), ["bench-4"] = Existing(12, 4), ["bench-5"] = Existing(-12, 4)
        };

        // Connect the garden to both apartment blocks and both cross streets.
        // Each seat branches off the bend immediately in front of its bench.
        var garden = GardenLayout.North;
        var south = TownLayout.NightlifeRoad + TownLayout.SidewalkOffset;
        var north = TownLayout.DistrictNorthRoad - TownLayout.SidewalkOffset;
        var west = garden.Path[0].X;
        var east = garden.Path[^1].X;
        var path = Branch(Existing(west, south), west, garden.Path[0].Z);
        town.ConnectWalks(path, Existing(west, north));
        foreach (var bend in garden.Path.Skip(1)) path = Branch(path, bend.X, bend.Z);
        town.ConnectWalks(path, Existing(east, south));
        town.ConnectWalks(path, Existing(east, north));
        foreach (var z in new[] { south, north })
        {
            var entrance = Branch(Existing(west, z), 0, z);
            town.ConnectWalks(entrance, Existing(east, z));
            town.ConnectWalks(entrance, Existing(0, 100));
        }
        foreach (var bench in garden.Benches)
            parkAisles[bench.Id] = Existing(bench.X, bench.Z + Math.Cos(bench.Yaw));

        var platform = town.Brain.Site("platform");
        var platformNode = Existing(platform.X, platform.Z);
        foreach (var (goal, slots) in TownLayout.ActivitySlots)
        foreach (var slot in slots)
        {
            if (slot.Viewing)
            {
                activityApproaches[slot.Id] = Existing(slot.ApproachX, slot.ApproachZ);
                continue;
            }
            var origin = goal switch
            {
                "catch" or "hopscotch" => lawn,
                "play" => slot.Z > 77 ? sandboxAisle : playAisle,
                "hall" => gate,
                "cafe" => slot.X < -8 ? westSidewalk : dinerSidewalk,
                "station-wait" => Existing(slot.X < -33 ? -41.9 : -25.1, -48.1),
                _ => parkAisles[goal]
            };
            var approach = new Point(slot.ApproachX, slot.ApproachZ);
            activityApproaches[slot.Id] = town.Walks[origin].Position.Distance(approach) < .01
                ? origin : Branch(origin, approach.X, approach.Z);
            // Both benches face the same deck. A passenger can walk directly to the
            // platform from the aisle instead of leaving via the far street corner.
            if (goal == "station-wait") town.ConnectWalks(activityApproaches[slot.Id], platformNode);
            // The playground sidewalk is open from either end. Visitors
            // approaching from school can step off at their own spot.
            if (goal == "hall" && approach.X > town.Walks[gate].Position.X)
                town.ConnectWalks(activityApproaches[slot.Id], corner);
        }
    }

    /// <summary>
    /// Resolves competing poses in priority order, starting with emergency responses and ending
    /// with ordinary appointments or occupied activity slots.
    /// </summary>
    /// <param name="id">Resident ID used to look up the participant, duty, and active reservation.</param>
    /// <returns>The current pose, or <see langword="null"/> if no special animation applies or the resident is inactive.</returns>
    internal ActivityPose? GetActivity(int id)
    {
        if (town.Intelligence is null || id < 0 || id >= town.Population) return null;
        if (town.Events.Incidents.Collision is { } hit && hit.Person.Id == id) return town.Events.Incidents.ImpactPose(hit);
        if (town.Events.Incidents.Fire.EvacuationPose(town.Residents[id]) is { } evacuation) return evacuation;
        if (town.Residents[id].State == "Running across") return null;
        if (town.Police.PolicePose(town.Residents[id]) is { } police) return police;
        if (town.Events.Gatherings.ConversationPose(town.Residents[id]) is { } conversation) return conversation;
        if (town.Schedule.Duties.TryGetValue(id, out var d) && d.Visit is { } visit)
            return town.VenueVisits.VenuePose(town.Residents[id], d, visit);
        if (d?.WalkHome != null)
        {
            var walker = town.Residents[id];
            return d.Pose.Length == 0 || walker.VisitStage.Length > 0 ? null :
                new(d.Key, d.Pose, walker.Position.X, walker.Position.Z, walker.Yaw, d.Progress);
        }
        if (town.Homes.Households[id].Rail >= 0) return town.Homes.BalconyPose(town.Residents[id]);
        if (town.Events.Breakdowns.InspectionPose(town.Residents[id]) is { } inspection) return inspection;
        if (town.Interiors.IndoorPose(town.Residents[id]) is { } indoors) return indoors;
        if (town.Brain.ActiveSlot(id) is not { Viewing: false } slot) return town.Schedule.AppointmentPose(town.Residents[id]);
        var n = town.Residents[id];
        if (n.VehicleId.HasValue || n.VisitStage.Length > 0 || n.Walking) return null;
        if (town.Brain.PlayPartner(id) is int peer && (peer >= town.Population || town.Brain.PlayPartner(peer) != id)) return null;
        var intent = town.Brain.GetCurrentIntent(id);
        return new(slot.Id, intent.Gesture, n.Position.X, n.Position.Z, n.Yaw, intent.ActionProgress);
    }

    internal PlaceHours[] GetPlaceHours() =>
        town.Intelligence?.PlaceSchedule(town.Hour, town.Weather, town.Population) ?? [];
}
