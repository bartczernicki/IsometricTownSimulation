using Americana.Simulation.Intelligence;

namespace Americana.Simulation;

public sealed partial record TownLayout
{
    // Each affordance has one reservation per physical place. Approach along a clear aisle,
    // then take the last step to the seat, facing the same direction as the furniture.
    internal sealed record ActivitySlot(string Id, double X, double Z, double Yaw, double ApproachX, double ApproachZ);
    internal static IReadOnlyDictionary<string, ActivitySlot[]> ActivitySlots { get; } = MakeActivitySlots();

    private static Dictionary<string, ActivitySlot[]> MakeActivitySlots()
    {
        var slots = new Dictionary<string, ActivitySlot[]>(StringComparer.Ordinal);
        static ActivitySlot[] Bench(string id, double x, double z, double yaw)
        {
            var sine = Math.Sin(yaw);
            var cosine = Math.Cos(yaw);
            return Enumerable.Range(0, 2).Select(i =>
            {
                var side = i == 0 ? -.66 : .66;
                var sx = x + side * cosine;
                var sz = z - side * sine;
                return new ActivitySlot($"{id}-{i}", sx + .02 * sine, sz + .02 * cosine, yaw, sx + sine, sz + cosine);
            }).ToArray();
        }
        (double X, double Z, double Yaw)[] benches =
            [(-6, 5, 0), (7, 6, 0), (7, -6, Math.PI), (-8, 10, 0), (10, 2, Math.PI / 2), (-10, 2, -Math.PI / 2)];
        for (var i = 0; i < benches.Length; i++)
        {
            var (x, z, yaw) = benches[i];
            slots[$"bench-{i}"] = Bench($"bench-{i}", x, z, yaw);
        }
        foreach (var seat in GardenLayout.North.Benches)
            slots[seat.Id] = Bench(seat.Id, seat.X, seat.Z, seat.Yaw);
        slots["station-wait"] = [.. Bench("station-bench-0", -39, -47.1, Math.PI), .. Bench("station-bench-1", -27, -47.1, Math.PI)];
        slots["cafe"] = Enumerable.Range(0, 6).Select(i =>
        {
            var side = i % 2 == 0 ? -1 : 1;
            var x = -12 + i / 2 * 3 + side * .92;
            return new ActivitySlot($"cafe-{i}", x, 35.65, -side * Math.PI / 2, x, 37.1);
        }).ToArray();
        slots["catch"] =
        [
            new("catch-0", 10.85, 76.25, Math.PI / 2, 10.85, 73.1),
            new("catch-1", 15.55, 76.25, -Math.PI / 2, 15.55, 73.1)
        ];
        slots["hopscotch"] =
        [
            new("hopscotch-0", 7.65, 73.85, 0, 7.65, 73.1),
            new("hopscotch-1", 9.05, 73.85, 0, 9.05, 73.1)
        ];
        slots["play"] =
        [
            new("swing", 3.45, 74.65, 0, 3.45, 73.25),
            new("slide", 5.45, 73.75, 0, 5.45, 73.25),
            new("sandbox-0", 3.7, 77.65, 0, 4.45, 76.7),
            new("sandbox-1", 5.1, 77.65, 0, 4.45, 76.7)
        ];
        // Small groups by the gate and along the path toward the rose garden.
        double[] groupX = [4.4, 3.3, 5.5, 7.2, 8.35, 9.5];
        slots["hall"] = Enumerable.Range(0, groupX.Length * 2).Select(i =>
        {
            var side = i % 2 == 0 ? 1 : -1;
            var x = groupX[i / 2];
            var z = side == 1 ? 71.1 : 72.05;
            return new ActivitySlot($"hall-{i}", x, z, side == 1 ? 0 : Math.PI, x, 71.1);
        }).ToArray();
        return slots;
    }
}

public sealed partial class TownSimulation
{
    public sealed record ActivityPose(string Id, string Kind, double X, double Z, double Yaw, double Progress, double Height = .43);
    public sealed record PlaceHours(string Id, string PlaceId, double Opens, double Closes, bool Open, int Visitors);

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
        var tomatoes = Branch(gardens, TomatoRow.X, TomatoRow.Z);
        Branch(tomatoes, CabbageRow.X, CabbageRow.Z);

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
        if (impact?.Person.Id == id) return ImpactPose(impact);
        if (fire?.Evacuees.TryGetValue(id, out var evacuee) == true) return EvacuationPose(neighbors[id], evacuee);
        if (neighbors[id].State == "Running across") return null;
        if (PolicePose(neighbors[id]) is { } police) return police;
        if (neighbors[id] is { Activity: "gathering", Walking: false } guest &&
            intelligence.GetCurrentIntent(id) is { Activity: "gathering", Gesture: "speaking" or "listening" } chat)
            return new($"gathering/{id}", chat.Gesture, guest.Position.X, guest.Position.Z, guest.Yaw, 0);
        if (duties.TryGetValue(id, out var d) && d.Visit is { } visit)
            return VenuePose(neighbors[id], d, visit);
        if (d?.WalkHome != null)
        {
            var walker = neighbors[id];
            return d.Pose.Length == 0 || walker.VisitStage.Length > 0 ? null :
                new(d.Key, d.Pose, walker.Position.X, walker.Position.Z, walker.Yaw, d.Progress);
        }
        if (homes[id].Rail >= 0) return BalconyPose(neighbors[id]);
        if (inspections.TryGetValue(id, out var stop) && stop.Stage is "stepping out" or "lifting" or "inspecting" or "closing")
        {
            var driver = neighbors[id];
            return new("motor-" + stop.Car.Id, stop.Stage, driver.Position.X, driver.Position.Z,
                driver.Yaw, stop.Stage switch
                {
                    "stepping out" => stop.Age,
                    "inspecting" => stop.Progress,
                    _ => stop.Hood
                });
        }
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
