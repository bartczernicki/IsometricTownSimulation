namespace IsometricTownSimulation.Layouts;

public sealed partial record TownLayout
{
    internal static readonly TreeSite[] ParkPlantings =
        [new(-10.5, 6.5, 5.1), new(10.9, -5, 4.1), new(-11, -11, 4.5), new(10.8, 8, 4.6)];
    internal static readonly GardenPoint[] NorthPlantings =
        [new(-15.5, 53), new(-15.5, 58), new(-33, 99.4), new(15.5, 53), new(15.5, 58), new(33, 99.4)];
    internal static readonly GardenPoint[] StreetHydrants =
        [new(-25, -26), new(-25, 26), new(27.6, -26), new(28.24, 33.29)];
    public IReadOnlyList<TreeSite> SquareTrees => ParkPlantings;
    public IReadOnlyList<GardenPoint> DistrictTrees => NorthPlantings;
    public IReadOnlyList<GardenPoint> Hydrants => StreetHydrants;
}
