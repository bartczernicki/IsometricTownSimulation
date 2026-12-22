namespace IsometricTownSimulation.Layouts;

public sealed partial record TownLayout
{
    public const double VisitorGateX = 100, VisitorRoadZ = 66;
    private static readonly GardenPoint[] Gates = [new(-VisitorGateX, VisitorRoadZ), new(VisitorGateX, VisitorRoadZ)];
    public IReadOnlyList<GardenPoint> VisitorGates => RoadZ.Length > 4 ? Gates : [];

    // Approach westbound on the storefront side so the truck bed faces the entrance.
    internal static readonly LoadingStop[] LoadingStops =
    [
        new("market", new(-9, 63.8), [31, 19, 18], [17, 16, 30]),
        new("diner", new(-2, 40.8), [31, 19, 18, 14], [13, 12, 16, 30]),
        new("tavern", new(-9.5, 87.8), [31, 19, 18, 22], [21, 20, 16, 30])
    ];
}
