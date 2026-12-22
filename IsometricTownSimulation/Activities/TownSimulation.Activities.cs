using IsometricTownSimulation.Activities;
using IsometricTownSimulation.Events.Scheduled;
using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Layouts;
using IsometricTownSimulation.Venues;

namespace IsometricTownSimulation;

public sealed partial class TownSimulation
{

    private readonly Dictionary<string, int> activityApproaches = new(StringComparer.Ordinal);

    private void ConnectActivityPaths()
    {
        int Existing(double x, double z) => walks.Single(w => w.Position.Distance(new(x, z)) < .01).Id;
        int Branch(int from, double x, double z)
        {
            var id = walks.Count;
            walks.Add(new(id, new(x, z)));
            Connect(walks, from, id);
            return id;
        }

        // Maple Court's plot opens onto Ott’s Bar street. Only the paved
        // center aisle is walkable between the raised vegetable beds.
        var gardens = Branch(Existing(-25.1, 84.9), -33.25, 84.9);
        Connect(walks, Existing(-41.9, 84.9), gardens);
        var tomatoes = Branch(gardens, VictoryGarden.TomatoRow.X, VictoryGarden.TomatoRow.Z);
        Branch(tomatoes, VictoryGarden.CabbageRow.X, VictoryGarden.CabbageRow.Z);

        var gate = Existing(4.4, 71.1);
        var playAisle = Branch(gate, 4.45, 73.15);
        var lawn = Branch(playAisle, 6.75, 73.1);
        var sandboxAisle = Branch(playAisle, 4.45, 76.7);
        var dinerSidewalk = Existing(-.5, 37.9);
        var westSidewalk = Existing(-14.9, 37.9);
        var parkAisles = new Dictionary<string, int>
        {
            ["bench-0"] = Branch(Existing(-12, 4), -9.4, 6),
            ["bench-1"] = Existing(12, 12), ["bench-2"] = Branch(Existing(12, -12), 10.8, -7),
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
        Connect(walks, path, Existing(west, north));
        foreach (var bend in garden.Path.Skip(1)) path = Branch(path, bend.X, bend.Z);
        Connect(walks, path, Existing(east, south));
        Connect(walks, path, Existing(east, north));
        foreach (var z in new[] { south, north })
        {
            var entrance = Branch(Existing(west, z), 0, z);
            Connect(walks, entrance, Existing(east, z));
            Connect(walks, entrance, Existing(0, 100));
        }
        foreach (var bench in garden.Benches)
            parkAisles[bench.Id] = Existing(bench.X, bench.Z + Math.Cos(bench.Yaw));

        foreach (var (goal, slots) in TownLayout.ActivitySlots)
        foreach (var slot in slots)
        {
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
            activityApproaches[slot.Id] = walks[origin].Position.Distance(approach) < .01
                ? origin : Branch(origin, approach.X, approach.Z);
            // The playground sidewalk is open from either end. Visitors
            // approaching from school can step off at their own spot.
            if (goal == "hall" && approach.X > walks[gate].Position.X)
                Connect(walks, activityApproaches[slot.Id], Existing(RoadX[2] - TownLayout.SidewalkOffset, approach.Z));
        }
    }

    public ActivityPose? GetActivity(int id)
    {
        if (intelligence is null || id < 0 || id >= population) return null;
        if (incidents.Collision is { } hit && hit.Person.Id == id) return incidents.ImpactPose(hit);
        if (incidents.Fire.EvacuationPose(neighbors[id]) is { } evacuation) return evacuation;
        if (neighbors[id].State == "Running across") return null;
        if (PolicePose(neighbors[id]) is { } police) return police;
        if (gatherings.ConversationPose(neighbors[id]) is { } conversation) return conversation;
        if (duties.TryGetValue(id, out var d) && d.Visit is { } visit)
            return VenuePose(neighbors[id], d, visit);
        if (d?.WalkHome != null)
        {
            var walker = neighbors[id];
            return d.Pose.Length == 0 || walker.VisitStage.Length > 0 ? null :
                new(d.Key, d.Pose, walker.Position.X, walker.Position.Z, walker.Yaw, d.Progress);
        }
        if (homes[id].Rail >= 0) return BalconyPose(neighbors[id]);
        if (breakdowns.InspectionPose(neighbors[id]) is { } inspection) return inspection;
        if (IndoorPose(neighbors[id]) is { } indoors) return indoors;
        if (intelligence.ActiveSlot(id) is not { } slot) return AppointmentPose(neighbors[id]);
        var n = neighbors[id];
        if (n.VehicleId.HasValue || n.VisitStage.Length > 0 || n.Walking) return null;
        if (intelligence.PlayPartner(id) is int peer && (peer >= population || intelligence.PlayPartner(peer) != id)) return null;
        var intent = intelligence.GetCurrentIntent(id);
        return new(slot.Id, intent.Gesture, n.Position.X, n.Position.Z, n.Yaw, intent.ActionProgress);
    }

    public PlaceHours[] GetPlaceHours() =>
        intelligence?.PlaceSchedule(hour, weather, population) ?? [];
}
