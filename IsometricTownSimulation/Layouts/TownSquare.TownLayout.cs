using IsometricTownSimulation.Activities;

namespace IsometricTownSimulation.Layouts;

public sealed partial record TownLayout
{
    public IReadOnlyList<GardenBench> SquareBenches => GardenBench.Square;
    public GardenPoint Bandstand => new(DailySchedule.Bandstand.X, DailySchedule.Bandstand.Z);
    public double BandstandRadius => 2.18;
    public IReadOnlyList<WalkingObstacle> SquareFixtures => SquareObstacles;

    // Include the stone edging of the beds and the magazine racks on the kiosk.
    // The clock viewing spot and the concert aisle stay clear of the raised beds.
    internal static readonly WalkingObstacle[] SquareObstacles =
    [
        new("fountain", 2, 1.5, 3.5, 0),
        new("clock", -7, -6, 2.4, 2.4),
        new("newsstand", -12, 25.4, 1.75, .98),
        new("square-bed-0", -8, -10.7, 1.775, .925),
        new("square-bed-1", 7.2, 10, 1.775, .925),
        new("square-bed-2", -9.3, 8.1, 1.775, .925),
        new("square-bed-3", 2.6, -6, 1.775, .925),
        new("square-bed-4", 3.5, 10, 1.775, .925),
        new("square-bed-5", -4.3, 10, 1.775, .925),
        .. GardenBench.Square.Select(b => b.Footprint),
        .. BandstandPosts()
    ];

    // Musicians can step onto the stage through the gaps between its six supports.
    private static IEnumerable<WalkingObstacle> BandstandPosts()
    {
        var center = DailySchedule.Bandstand;
        for (var i = 0; i < 6; i++)
        {
            var angle = i * Math.PI / 3;
            yield return new($"gazebo-post-{i}", center.X + 1.91 * Math.Cos(angle),
                center.Z + 1.91 * Math.Sin(angle), .075, 0);
        }
    }
}
