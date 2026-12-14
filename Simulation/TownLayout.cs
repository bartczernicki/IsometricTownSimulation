namespace Americana.Simulation;

public sealed record DistrictSite(string Id, double X, double Z, int FacingX = 0, int FacingZ = 1,
    double Width = 0, double Depth = 0);

// The rendered gravel and the navigation graph use the same bends. The two
// seats on each bench face the path, with enough room for a walker to pass.
public sealed record GardenPoint(double X, double Z);
public sealed record GardenBench(string Id, double X, double Z, double Yaw);
public sealed record GardenLayout(GardenPoint[] Path, GardenBench[] Benches)
{
    internal static readonly GardenLayout North = new(
        [new(-14.9, 100), new(-12.2, 100), new(-10.4, 99.35),
         new(-8.5, 98.7), new(-6.5, 98.7), new(-4.5, 98.7), new(-2.5, 99.35),
         new(0, 100), new(2.5, 100.65), new(4.5, 101.3), new(6.5, 101.3),
         new(8.5, 101.3), new(10.4, 100.65), new(12.2, 100), new(14.9, 100)],
        [new("bench-6", -6.5, 97.7, 0), new("bench-7", 6.5, 102.3, Math.PI)]);
}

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

    // Keep every apartment number as the courts spread over three blocks.
    // Width follows the street, depth runs from the entrance into the lot.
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

    // Apartment banks face the avenue beside the door. Keep the letter slot
    // and the carrier's stance aligned on both sides of the street.
    public sealed record MailBank(string Home, double X, double Z, int Facing);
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
