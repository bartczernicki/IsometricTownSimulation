namespace Americana.Simulation;

public sealed record DistrictSite(string Id, double X, double Z, int FacingX = 0, int FacingZ = 1);

public sealed partial record TownLayout(double[] RoadX, double[] RoadZ)
{
    internal const double DistrictNorthRoad = 90;
    internal const double SidewalkOffset = 5.1;
    public static double[] OriginalRows => [-43, -20, 20, 43];
    internal static ReadOnlySpan<double> DistrictRoads => [-43, -20, 20, 43, 66, DistrictNorthRoad];
    public static double[] DistrictRows => DistrictRoads.ToArray();
    public IReadOnlyList<DistrictSite> Sites => RoadZ.Length > 4 ? CompactSites : [];
    internal static IReadOnlyList<DistrictSite> CompactSites { get; } = Array.AsReadOnly<DistrictSite>(
    [
        new("school", 7.5, 60.9), new("market", -7.5, 60.9), new("library", -4.4, 71.1, 0, -1),
        new("cooperative", 0, 71.1, 0, -1), new("hall", 4.4, 71.1, 0, -1), new("memorial", 13, 71.1),
        new("home-3", -28.05, 74.1, 1), new("home-4", 28.05, 74.1, -1),
        new("home-5", -28.05, 51.2, 1), new("home-6", 28.05, 51.2, -1),
        new("home-7", -28.05, 57.8, 1), new("home-8", 28.05, 57.8, -1),
        new("tavern", -8, DistrictNorthRoad - SidewalkOffset),
        new("press", 6, DistrictNorthRoad - SidewalkOffset)
    ]);
    public double CenterZ => (RoadZ[0] + RoadZ[^1]) / 2;
    public double Depth => RoadZ[^1] - RoadZ[0] + 26;
    public double PlayableArea => (RoadX[^1] - RoadX[0]) * (RoadZ[^1] - RoadZ[0]);
    public double OriginalPlayableArea => 94 * 86;
    internal static double NavigableNorth => Math.Max(DistrictNorthRoad + SidewalkOffset, CompactSites.Max(s => s.Z));
    public int StreetCorners => RoadX.Length * RoadZ.Length * 4;
}
