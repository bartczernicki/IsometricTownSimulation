namespace IsometricTownSimulation.Layouts;

/// <summary>
/// Describes the streets, buildings, and fixed features shared by the simulation
/// and the renderer. Each feature's layout data lives in a separate partial file.
/// </summary>
public sealed partial record TownLayout(double[] RoadX, double[] RoadZ)
{
    public const double OuterAvenue = 77;
    public GardenPoint[] Extensions => RoadZ.Length > 4 ?
        [new(-OuterAvenue, 43), new(OuterAvenue, 43), new(-OuterAvenue, 66), new(OuterAvenue, 66)] : [];
    internal const double NightlifeRoad = 90;
    internal const double DistrictNorthRoad = 110;
    internal const double SidewalkOffset = 5.1;
    public static double[] OriginalRows => [-43, -20, 20, 43];
    internal static ReadOnlySpan<double> DistrictRoads => [-43, -20, 20, 43, 66, NightlifeRoad, DistrictNorthRoad];
    public static double[] DistrictRows => DistrictRoads.ToArray();
    public IReadOnlyList<DistrictSite> Sites => RoadZ.Length > 4 ? CompactSites : [];
    public GardenLayout? Garden => RoadZ.Length > 4 ? GardenLayout.North : null;

    /// <summary>
    /// Places an apartment court by its stable building number with the door facing the inner avenue.
    /// Width runs along the street and depth extends into the lot.
    /// </summary>
    /// <param name="id">The numeric home ID used to select the block and side of the street.</param>
    /// <returns>The court site with its entrance, facing direction and dimensions.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The home ID is outside the range 3 through 8.</exception>
    private static DistrictSite Court(int id)
    {
        var (z, width) = id switch
        {
            3 or 4 => (74.3, 5.95),
            5 or 6 => (54.5, 10.6),
            7 or 8 => (100.0, 7.8),
            _ => throw new ArgumentOutOfRangeException(nameof(id))
        };
        var side = id % 2 == 0 ? 1 : -1;
        return new($"home-{id}", side * 28.05, z, -side, 0, width, 11);
    }
    internal static IReadOnlyList<DistrictSite> CompactSites { get; } = Array.AsReadOnly<DistrictSite>(
    [
        new("firehouse", -55, 60.9), new("studio", -62, 71.1, 0, -1),
        new("school", 7.5, 60.9), new("market", -7.5, 60.9), new("library", -4.4, 71.1, 0, -1),
        new("cooperative", 0, 71.1, 0, -1), new("hall", 4.4, 71.1, 0, -1), new("memorial", 13, 71.1),
        Court(3), Court(4), Court(5), Court(6), Court(7), Court(8),
        new("tavern", -8, NightlifeRoad - SidewalkOffset),
        new("press", 6, NightlifeRoad - SidewalkOffset)
    ]);
    internal static readonly IReadOnlyDictionary<string, string> CourtNames =
        Enumerable.Range(3, 6).ToDictionary(i => $"home-{i}",
            i => $"{(i % 2 == 1 ? "Maple" : "Elm")} Court · {(i - 3) / 2 + 1}");
    internal static readonly MailBank[] CourtMail = CompactSites.Where(s => s.Id.StartsWith("home-", StringComparison.Ordinal))
        .Select(s => new MailBank(s.Id, s.X + .07 * s.FacingX, s.Z - 1.72, s.FacingX)).ToArray();
    public IReadOnlyList<MailBank> MailBanks => RoadZ.Length > 4 ? CourtMail : [];
    public double CenterZ => (RoadZ[0] + RoadZ[^1]) / 2;
    public double Depth => RoadZ[^1] - RoadZ[0] + 26;
    public double PlayableArea => (RoadX[^1] - RoadX[0]) * (RoadZ[^1] - RoadZ[0]) + (RoadZ.Length > 4 ? 2 * (OuterAvenue - RoadX[^1]) * 23 : 0);
    public double OriginalPlayableArea => 94 * 86;
    internal static double NavigableNorth => Math.Max(DistrictNorthRoad + SidewalkOffset, CompactSites.Max(s => s.Z));
    public int StreetCorners => (RoadX.Length * RoadZ.Length + Extensions.Length) * 4;
}
