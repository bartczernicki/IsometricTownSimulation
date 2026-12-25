namespace IsometricTownSimulation.Layouts;

public sealed partial record TownLayout
{
    // The wider bases, rather than the narrow shafts, determine lamp clearance.
    private const double LampBase = .27;
    private static readonly GardenPoint[] DowntownLamps =
    [
        new(-24, -35), new(-26.45, -9), new(-26.45, 8.4), new(-24, 33),
        new(-15.75, -35), new(-13.05, -10), new(-13.05, 8), new(-14.05, 35.7),
        new(15.75, -35), new(13.05, -10), new(13.05, 8), new(15.7, 33),
        new(26.05, -38.8), new(23.75, -6.5), new(23.75, 6.5), new(27.8, 23.6),
        new(-37, -28.05), new(-6.15, -27.35), new(10.7, -27.25), new(39.8, -26),
        new(-37, 26), new(2, 27.75), new(15.8, 26), new(40.42, 32.26)
    ];
    private static readonly GardenPoint[] DistrictLamps =
    [
        new(-15.95, 54.85), new(15.95, 54.85),
        new(-28.6, 48.85), new(28.6, 48.85), new(-26.85, 97.3), new(26.85, 97.3),
        new(-25.4, 116), new(-16.75, 116), new(16.9, 116), new(25.4, 116),
        new(37.83, 82.4), new(-28.58, 83.75),
        new(-15.8, 83.53), new(-.67, 83.82), new(12.36, 83.9),
        new(-70, 47.2), new(-54.5, 47.2), new(70, 47.2), new(54.5, 47.2),
        new(-12.18, 101.45), new(-1.66, 97.43), new(12.18, 98.55), new(1.66, 102.57)
    ];
    public double LampRadius => LampBase;
    public IReadOnlyList<GardenPoint> StreetLamps => RoadZ.Length > 4
        ? [.. DowntownLamps, .. DistrictLamps] : DowntownLamps;

    // Fix the planting locations and trunk sizes along walking routes. The renderer
    // still varies the leaves, but never adds or omits a solid trunk at random.
    private static readonly TreeSite[] VergePlantings =
    [
        new(-42.9, -37, 5.6), new(-42.9, 37, 4.6), new(-26, -38.8, 6.4), new(-26, 38.8, 5.1),
        new(27.84, -38.8, 5.8), new(26.3, 38.92, 4.3), new(42.9, -37, 5.2), new(40.56, 34.84, 4.9),
        new(-53.35, -40, 5.1), new(-54, -23, 5.6), new(-54, -17, 4.2),
        new(-54, 17, 4.9), new(-54, 23, 5.1), new(-53.35, 47, 4.5),
        new(53.35, -40, 4.7), new(54, -23, 5.4), new(54, -17, 5.7),
        new(54, 17, 5.2), new(54, 23, 4.7), new(53.35, 47, 4.8)
    ];
    // Leave the outer parking bays and their approach curves clear of trunks.
    private static readonly TreeSite[] OuterPlantings =
    [
        new(-86, 47.2, 4.8), new(86, 47.2, 5.2), new(-56.5, 32.1, 4), new(56.5, 32.1, 4),
        new(-74, 35.4, 6), new(74, 35.4, 6), new(-81, 35.4, 4), new(81, 35.4, 4),
        new(56.7, 52.95, 5), new(63, 53.1, 5.5), new(66.6, 56.2, 5.2),
        new(59, 32, 6), new(63, 32, 5.4), new(57, 76, 6), new(76, 79, 5),
        new(80, 75, 6.2), new(84, 47.2, 5.4), new(63, 79, 6.3),
        new(-39.32, 79.4, 4.95), new(13.5, 80.63, 4.51)
    ];
    public IReadOnlyList<TreeSite> VergeTrees => VergePlantings;

    // Stack the freight beside each column to leave a continuous aisle between
    // the benches and the train. The columns also clear the end crosswalks.
    private static readonly GardenPoint[] PlatformSupports = [new(-41, -47.1), new(-24.25, -47.1)];
    private static readonly GardenPoint[] PlatformFreight = [new(-42.9, -47.1), new(-23.1, -47.1)];
    public IReadOnlyList<GardenPoint> PlatformPosts => PlatformSupports;
    public IReadOnlyList<GardenPoint> PlatformCrates => PlatformFreight;
    public IReadOnlyList<GardenBench> PlatformBenches => GardenBench.Platform;

    // Read other layout partials only after initialization. SceneGeometry indexes
    // these once, alongside the building walls and the rails of the active racks.
    internal static WalkingObstacle[] StreetObstacles =>
    [
        .. Signals.SelectMany(s => new WalkingObstacle[]
        {
            new("walk-signal", s.X - s.WalkPostOffset, s.Z - s.WalkPostOffset, .18, 0),
            new("walk-signal", s.X + s.WalkPostOffset, s.Z + s.WalkPostOffset, .18, 0),
            new("signal", s.X - s.SignalPostOffset, s.Z + s.SignalPostOffset, .25, 0),
            new("signal", s.X + s.SignalPostOffset, s.Z - s.SignalPostOffset, .25, 0)
        }),
        .. DowntownLamps.Concat(DistrictLamps).Select(p => new WalkingObstacle("lamp", p.X, p.Z, LampBase, 0)),
        .. VergePlantings.Concat(NorthPlantings).Concat(OuterPlantings).Concat(ParkPlantings).Select(t => t.Trunk),
        .. StreetHydrants.Select(h => new WalkingObstacle("hydrant", h.X, h.Z, .325, 0)),
        .. MailRoute.Select(m => new WalkingObstacle("mailbox", m.BoxX, m.BoxZ, .37, .37)),
        .. PlatformSupports.Select(p => new WalkingObstacle("platform-post", p.X, p.Z, .1, 0)),
        .. PlatformFreight.Select(p => new WalkingObstacle("platform-crates", p.X, p.Z, .5, .47)),
        .. GardenBench.Platform.Select(b => b.Footprint),
        .. GardenLayout.North.Benches.Select(b => b.Footprint),
        new("press-bed", 13, 82.24, .92, .545), new("press-bed", -.68, 80.57, .665, .86),
        new("outer-bench", 62, 56.14, 1.5, .38), new("outer-bench", 62, 75.64, 1.5, .38),
        new("outer-bed", 66.1, 53.09, 1.725, .635), new("outer-bed", 66.1, 76.1, 1.725, .635),
        .. CourtFixtures()
    ];

    private static IEnumerable<WalkingObstacle> CourtFixtures()
    {
        // Keep the doorstep and the carrier's position open between the mail banks.
        foreach (var bank in CourtMail)
        {
            var court = CompactSites.Single(s => s.Id == bank.Home);
            foreach (var side in new[] { -1, 1 })
            {
                yield return new("mail-bank", bank.X - bank.Facing * .2,
                    court.Z + side * (court.Z - bank.Z), .21, .56);
                // The door leaf sits .33 beyond the wall, the flower box only .14.
                yield return new("flower-box", court.X - court.FacingX * .19,
                    court.Z + side * (court.Width / 2 - .94), .25, .725);
            }
            yield return new("drying-green-fence", court.X - court.FacingX * (court.Depth + 1.62),
                court.Z, .1, court.Width / 2);
        }

        // The victory plots have an open aisle for the two gardeners. The gap
        // between the split pickets opposite the plots leads into the wash yard.
        foreach (var x in new[] { -3.53, -1.65, 1.65, 3.53 })
            yield return new("vegetable-plot", -33.25 + x, 81.3, .76, 2.75);
        yield return new("plot-fence", -33.25, 78.04, 5.05, .1);
        yield return new("plot-crate", -37.79, 84, .5, .47);
        yield return new("wash-fence", 28.12, 79.63, .1, 1.66);
        yield return new("wash-fence", 28.12, 83.82, .1, .71);
        yield return new("wash-fence", 38.38, 81.25, .1, 3.28);
        yield return new("wash-shed", 33.25, 77.98, 4.53, .1);
        foreach (var side in new[] { -1, 1 })
        {
            yield return new("plot-fence", -33.25 + side * 5.15, 81.3, .1, 3.24);
            yield return new("wash-bed", 33.25 + side * 4.61, 83.76, .5, .76);
            yield return new("utility-pole", side * 41.15, 59.4, .14, 0);

            // Keep the four entrances and the winding gravel walk through Court Gardens open.
            yield return new("garden-bed", side * 3.35, 100 + side * 2.94, .985, .535);
            yield return new("garden-bed", side * 9.45, 100 + side * 2.94, .985, .535);
            yield return new("garden-bed", side * 6.35, 100 - side * 1.78, 1.475, .7);
            yield return new("hedge", side * 6.5, 100 + side * 3.51, 2.49, .325);
            yield return new TreeSite(side * 11.8, 100 + side * 2.67, 4.8).Trunk;
            yield return new TreeSite(side * 3.38, 100 - side * 2.42, 4.18).Trunk;
        }
    }
}
