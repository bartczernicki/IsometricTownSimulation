namespace Americana.Simulation;

public sealed record VehicleObstacle(string Id, double MinX, double MinZ, double MaxX, double MaxZ);
public sealed record SceneryCar(int Id, double X, double Z, double Yaw);
public sealed record ParkingSite(int Id, double X, double Z, double Yaw, bool IsService);
public sealed record SignalSite(int Node, double X, double Z, double Offset);

public sealed partial record TownLayout
{
    // Ground-level obstructions. Roof overhangs and marquees above traffic aren't walls.
    internal static readonly VehicleObstacle[] Obstacles =
    [
        new("barber", -37.45, -14.5, -28.95, -5.5),
        new("pharmacy", -37.45, -4.5, -28.95, 4.5),
        new("bakery", -37.45, 5.5, -28.95, 14.5),
        new("hardware", -14.6, -36.25, -5.4, -27.75),
        new("books", -4.6, -36.25, 4.6, -27.75),
        new("post", 5.4, -36.25, 14.6, -27.75),
        new("general", 3, 27.75, 15, 36.25),
        new("theatre", -41, 27, -25, 37.6),
        new("diner", -15.25, 27.5, 1.25, 34.4),
        new("patio", -13.3, 34.75, -4.7, 36.5),
        new("newsstand", -14.15, 24.15, -9.85, 26.65),
        new("garage", 26, 24.5, 40, 32.7),
        new("pump-west", 29.2, 33.5, 30.9, 34.6),
        new("pump-east", 35.6, 33.5, 37.3, 34.6),
        new("station", -41, -37.25, -25, -28.75),
        new("anderson", 25.8, -15.25, 37.4, -4.75),
        new("bennett", 25.8, 4.75, 37.4, 15.25),
        new("wilson", 27.75, -37.4, 38.25, -25.8),
        new("school", 1, 51.05, 14, 60.9),
        new("market", -14, 50.54, -1, 60.9),
        new("library", -6.4, 71.1, -2.4, 79.46),
        new("cooperative", -2, 71.1, 2, 79.46),
        new("playground", 2.4, 71.5, 6.4, 79.1),
        new("memorial", 9.5, 70.25, 16.5, 71.95),
        new("play-lawn", 6.6, 72.6, 16.4, 78.9),
        // Court bounds include the planters and fenced back gardens.
        new("home-3", -39.81, 71.17, -27.73, 77.03),
        new("home-4", 27.73, 71.17, 39.81, 77.03),
        new("home-5", -38.38, 48.34, -28.05, 54.06),
        new("home-6", 28.05, 48.34, 38.38, 54.06),
        new("home-7", -38.38, 54.94, -28.05, 60.66),
        new("home-8", 28.05, 54.94, 38.38, 60.66),
        new("tavern", -14, 79.7, -2, 84.9),
        new("press", .5, 79.7, 11.5, 84.9),
        new("maple-yard", -38.4, 77.6, -28.05, 84.5),
        new("elm-yard", 28.05, 77.6, 38.4, 84.5)
    ];
    internal static readonly SceneryCar[] ParkedScenery = [new(93, 41.15, -33, 0)];
    private static readonly SignalSite[] Signals = [new(9, -20, 20, 0), new(10, 20, 20, 11)];
    public VehicleObstacle[] VehicleObstacles => Obstacles;
    public SceneryCar[] SceneryCars => ParkedScenery;
    public SignalSite[] SignalSites => Signals;
    public ParkingSite[] ParkingBays { get; init; } = [];
    public ParkingSite[] ServiceBays { get; init; } = [];

    public static string SignalPhaseAt(int node, double elapsed)
    {
        var seconds = (elapsed + Signals[node - 9].Offset) % 46;
        return seconds switch
        {
            < 18 => "east-west",
            < 21 => "east-amber",
            < 23 => "clear",
            < 41 => "north-south",
            < 44 => "north-amber",
            _ => "clear"
        };
    }
}
