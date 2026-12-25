namespace IsometricTownSimulation.Layouts;

public sealed partial record TownLayout
{
    internal static readonly TreeSite[] ParkPlantings =
        [new(-10.5, 6.5, 5.1), new(10.9, -5, 4.1), new(-11, -11, 4.5), new(10.8, 8, 4.6)];
    // The last pair stands behind the drying greens, outside the apartment buildings.
    internal static readonly TreeSite[] NorthPlantings =
        [new(-15.95, 53, 4.8), new(-15.95, 58, 4.3), new(-41.15, 99.4, 5.2),
         new(15.95, 53, 4.2), new(15.95, 58, 5.1), new(41.15, 99.4, 4.6)];
    internal static readonly GardenPoint[] StreetHydrants =
        [new(-26, -26.5), new(-28, 26.52), new(27.05, -26), new(39.6, 33.25)];
    public IReadOnlyList<TreeSite> SquareTrees => ParkPlantings;
    public IReadOnlyList<TreeSite> DistrictTrees => RoadZ.Length > 4 ? [.. NorthPlantings, .. OuterPlantings] : [];
    public IReadOnlyList<GardenPoint> Hydrants => StreetHydrants;
}
