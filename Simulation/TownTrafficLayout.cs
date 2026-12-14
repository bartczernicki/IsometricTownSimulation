namespace Americana.Simulation;

public sealed record VehicleObstacle(string Id, double MinX, double MinZ, double MaxX, double MaxZ);
public sealed record SceneryCar(int Id, double X, double Z, double Yaw);
public sealed record ParkingSite(int Id, double X, double Z, double Yaw, bool IsService);
public sealed record CrossingArm(int Node, int Edge);
public sealed record SignalSite(int Node, double X, double Z, double Offset);
public sealed record StopSignSite(int Node, int DirectionX, double X, double Z);

public sealed partial record TownLayout
{
    // Court doors face the inner avenues. Reserve the planters, foundation
    // trim and fenced drying green at the back when fitting the parking bays.
    private static VehicleObstacle CourtBounds(int id)
    {
        var site = Court(id);
        var front = site.X + site.FacingX * .32;
        var back = site.X - site.FacingX * (site.Depth + 1.8);
        var half = site.Width / 2 + .15;
        return new(site.Id, Math.Min(front, back), site.Z - half, Math.Max(front, back), site.Z + half);
    }

    // Ground-level obstructions. Roof overhangs and marquees above traffic aren't walls.
    internal static readonly VehicleObstacle[] Obstacles =
    [
        new("barber", -37.45, -14.5, -28.95, -5.5),
        new("pharmacy", -37.45, -4.5, -28.95, 4.5),
        new("bakery", -37.45, 5.5, -28.95, 14.5),
        new("hardware", -14.6, -36.25, -5.4, -27.75),
        new("books", -4.6, -36.25, 4.6, -27.75),
        new("post", 5.4, -36.25, 14.6, -27.75),
        new("police", 3, 27.75, 15, 36.25),
        new("theatre", -41, 27, -25, 37.6),
        new("diner", -15.25, 27.5, 1.25, 34.4),
        new("patio", -13.3, 34.75, -4.7, 36.5),
        new("newsstand", -14.15, 24.15, -9.85, 26.65),
        // Only the walls and service desk are solid. The yard is private
        // and the two through lanes are admitted by the workshop controller.
        new("garage-back", 27, 24.5, 39, 24.63),
        new("garage-divider", 27, 27.95, 39, 28.05),
        new("garage", 27, 31.4, 39, 32.7),
        new("pump-west", 29.2, 33.5, 30.9, 34.6),
        new("pump-east", 35.6, 33.5, 37.3, 34.6),
        new("station", -41, -37.25, -25, -28.75),
        new("anderson", 25.8, -15.25, 37.4, -4.75),
        new("bennett", 25.8, 4.75, 37.4, 15.25),
        new("wilson", 27.75, -37.4, 38.25, -25.8),
        new("firehouse", -71, 49.9, -53, 60.9),
        new("studio", -69, 71.1, -55, 79.6),
        new("school", 1, 51.05, 14, 60.9),
        new("market", -14, 50.54, -1, 60.9),
        new("library", -6.4, 71.1, -2.4, 79.46),
        new("cooperative", -2, 71.1, 2, 79.46),
        new("playground", 2.4, 71.5, 6.4, 79.1),
        new("memorial", 9.5, 70.25, 16.5, 71.95),
        new("play-lawn", 6.6, 72.6, 16.4, 78.9),
        CourtBounds(3), CourtBounds(4), CourtBounds(5), CourtBounds(6), CourtBounds(7), CourtBounds(8),
        new("tavern", -14, 79.7, -2, 84.9),
        new("press", .5, 79.7, 11.5, 84.9),
        new("maple-yard", -38.4, 77.6, -28.05, 84.5),
        new("elm-yard", 28.05, 77.6, 38.4, 84.5),
        new("court-garden", -13.8, 95.95, 13.8, 104.05)
    ];
    internal static readonly SceneryCar[] ParkedScenery = [new(93, 41.15, -33, 0)];
    private static readonly SignalSite[] Signals =
        [new(9, -20, 20, 0), new(10, 20, 20, 11), new(5, -20, -20, 12), new(6, 20, -20, 23)];
    private static readonly CrossingArm[] MissingArms =
    [
        // Keep the inner crossings at the railway and garden T junctions.
        new(1, 3), new(2, 1), new(25, 3), new(26, 1),
        // Cross on the town side of both loops, clear of the bends and tunnel approaches.
        new(28, 1), new(28, 2), new(30, 0), new(30, 1), new(30, 3),
        new(29, 3), new(29, 2), new(31, 0), new(31, 1), new(31, 3)
    ];
    public CrossingArm[] RemovedCrossings => RoadZ.Length > 4 ? MissingArms : [];
    public CrossingArm[] SidewalkEnds { get; init; } = [];
    private static readonly int[] StopJunctions = [];
    internal static bool HasStopSign(int node, bool eastWest) => eastWest && StopJunctions.Contains(node);
    public StopSignSite[] StopSigns =>
        (from node in StopJunctions
         from direction in new[] { -1, 1 }
         select new StopSignSite(node, direction, RoadX[node % 4] - direction * 4.5,
             RoadZ[node / 4] + direction * 3.9)).ToArray();
    public VehicleObstacle[] VehicleObstacles => Obstacles;
    public SceneryCar[] SceneryCars => ParkedScenery;
    public SignalSite[] SignalSites => Signals;
    internal static bool HasSignal(int node) => SignalIndex(node) >= 0;
    private static int SignalIndex(int node)
    {
        for (int i = 0; i < Signals.Length; i++) if (Signals[i].Node == node) return i;
        return -1;
    }
    internal static SignalSite SignalAt(int node) => Signals[SignalIndex(node)];
    public ParkingSite[] ParkingBays { get; init; } = [];
    public ParkingSite[] ServiceBays { get; init; } = [];

    public static string SignalPhaseAt(int node, double elapsed)
    {
        var seconds = (elapsed + SignalAt(node).Offset) % 46;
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
