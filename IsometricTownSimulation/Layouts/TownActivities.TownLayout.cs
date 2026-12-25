namespace IsometricTownSimulation.Layouts;

public sealed partial record TownLayout
{
    internal static readonly WalkingObstacle[] PatioTables =
        [new("table-0", -12, 35.65, .5, 0), new("table-1", -9, 35.65, .5, 0), new("table-2", -6, 35.65, .5, 0)];
    public IReadOnlyList<WalkingObstacle> CafeTables => PatioTables;

    internal static IReadOnlyDictionary<string, ActivitySlot[]> ActivitySlots { get; } = MakeActivitySlots();

    /// <summary>
    /// Builds seating, play, and meeting positions together with their walkable approach points.
    /// </summary>
    /// <returns>Activity IDs mapped to ordered slots with stable IDs, world positions, and headings.</returns>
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
                return new ActivitySlot($"{id}-{i}", sx + .02 * sine, sz + .02 * cosine, yaw, sx + sine, sz + cosine, id);
            }).ToArray();
        }
        foreach (var seat in GardenBench.Square.Concat(GardenLayout.North.Benches))
            slots[seat.Id] = Bench(seat.Id, seat.X, seat.Z, seat.Yaw);
        slots["station-wait"] = GardenBench.Platform.SelectMany(b => Bench(b.Id, b.X, b.Z, b.Yaw)).ToArray();
        slots["cafe"] = Enumerable.Range(0, 6).Select(i =>
        {
            var side = i % 2 == 0 ? -1 : 1;
            var table = PatioTables[i / 2];
            var x = table.X + side * .92;
            var id = $"cafe-{i}";
            return new ActivitySlot(id, x, table.Z, -side * Math.PI / 2, x, table.Z + 1.45, id);
        }).ToArray();
        var yard = PlaygroundLayout.District;
        slots["catch"] =
        [
            new("catch-0", yard.CatchX[0], yard.CatchZ, Math.PI / 2, yard.CatchX[0], 73.1),
            new("catch-1", yard.CatchX[1], yard.CatchZ, -Math.PI / 2, yard.CatchX[1], 73.1)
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
            new("sandbox-0", 3.7, 77.65, 0, 4.45, 76.8),
            new("sandbox-1", 5.1, 77.65, 0, 4.45, 76.8)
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
        // Visitors share a route to the landmark, then step to their own spot.
        // Leave the through path open between the two rows at the rose garden.
        void View(string id, double x, double z, double yaw, params (double X, double Z)[] places)
        {
            slots[id] = places.Select((p, i) => new ActivitySlot($"{id}-{i}", p.X, p.Z, yaw, x, z, Viewing: true)).ToArray();
        }
        View("memorial", 13, 71.1, 0,
            (10.4, 71.52), (11.15, 71.52), (11.9, 71.52), (12.65, 71.52), (13.4, 71.52), (14.15, 71.52),
            (10.55, 70.42), (11.3, 70.42), (12.05, 70.42), (12.8, 70.42), (13.55, 70.42), (14.3, 70.42));
        View("gazebo", 12, -9, -Math.PI / 2,
            (10.25, -10.8), (10.25, -9.9), (10.25, -9), (10.25, -8.1),
            (11.22, -10.6), (11.22, -9.7), (11.22, -8.8), (11.22, -7.9));
        View("fountain", 5, 4, -2.05,
            (6.75, 1.6), (7.7, 1.6), (6.3, 2.5), (7.4, 2.5),
            (6, 3.35), (7.2, 3.35), (5.9, 4.85), (7.1, 4.85));
        View("clock", -7, -9, 0,
            (-7.95, -9.18), (-7.1, -9.18), (-6.25, -9.18), (-5.4, -9.18), (-4.55, -9.18), (-3.7, -9.18));
        View("newsstand", -12, 26.8, Math.PI, (-13.4, 26.8), (-12.65, 26.8), (-10.9, 26.8));
        return slots;
    }
}
