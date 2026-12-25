namespace IsometricTownSimulation.Layouts;

public sealed partial record TownLayout
{
    // Leave a sidewalk along both the front and the side of each corner lot.
    internal static readonly CottageSite[] CottageSites =
    [
        new("home-0", "Anderson", 33, -8.9, -1, 0),
        new("home-1", "Bennett", 33, 8.9, -1, 0),
        new("home-2", "Wilson", 33, -33, 0, 1)
    ];
    public IReadOnlyList<CottageSite> Cottages => CottageSites;

    // All three boxes face the east avenue. At Wilson's corner the mailbox
    // is beside the house, between the parking space and the crossing.
    public sealed record MailStop(double X, double Z, int FacingX = 0, int FacingZ = 1);

    /// <summary>
    /// Selects the postal circuit for the active map. The original layout has six north-facing stops,
    /// each approached from one corner.
    /// </summary>
    /// <param name="expanded">Set to <see langword="true"/> for the extended layout with cottage mailboxes.</param>
    /// <returns>The delivery locations and carrier facing directions in route order.</returns>
    internal static MailStop[] MailRoute(bool expanded) => expanded ?
    [
        .. CottageSites.Select(c => new MailStop(c.MailStand.X, c.MailStand.Z, -1, 0)),
        new(-8.2, -26.15), new(12, 38.75), new(-27.9, 12.95)
    ] : [new(25.7, -7.05), new(25.7, 12.95), new(25.7, -30.05), new(-12, -26.15), new(12, 38.75), new(-25.5, 12.95)];
    public MailStop[] MailStops => MailRoute(RoadZ.Length > 4);

    // Walkers rounding the bumpers of the two curb bays need a clear
    // return to the sidewalk before reaching the next fence or mailbox.
    internal static readonly Geometry.Point[] CottageRefuges = CottageSites.Select(c => c.CurbReturn).ToArray();

    /// <summary>
    /// Computes the ground area to keep clear of parking bays, including the apartment court,
    /// planters, foundation trim, and fenced yard.
    /// </summary>
    /// <param name="id">The court's numeric home ID, from 3 through 8.</param>
    /// <returns>An obstacle aligned to the town axes and labeled with the home ID.</returns>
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
        .. CottageSites.Select(c => c.Bounds(-c.FenceHalfWidth, c.FenceHalfWidth, -4.4, c.FenceDepth + .2)),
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

    /// <summary>Applies the junction's timing offset to the repeating 46-second traffic signal cycle.</summary>
    /// <param name="node">The street node ID of a junction equipped with a traffic signal.</param>
    /// <param name="elapsed">Elapsed simulation time in seconds.</param>
    /// <returns>The active green or amber phase by direction, or <c>clear</c> while both directions are stopped.</returns>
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
