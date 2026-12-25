namespace IsometricTownSimulation.Layouts;

public sealed partial record TownLayout
{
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
