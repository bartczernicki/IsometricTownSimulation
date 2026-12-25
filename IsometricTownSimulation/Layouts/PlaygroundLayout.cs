namespace IsometricTownSimulation.Layouts;

/// <summary>World coordinates shared by the school district’s walking paths and scenery.</summary>
public sealed record PlaygroundLayout
{
    internal static readonly PlaygroundLayout District = new();

    // Keep the footway at z=71.1 and the play aisle at z=73.1 clear on both sides.
    public WalkingObstacle Memorial { get; } = new("memorial", 12.3, 72.24, 1.7, .34);
    internal VehicleObstacle MemorialBounds => new(Memorial.Id, Memorial.X - Memorial.HalfWidth,
        Memorial.Z - Memorial.HalfDepth, Memorial.X + Memorial.HalfWidth, Memorial.Z + Memorial.HalfDepth);
    public VehicleObstacle Lawn { get; } = new("play-lawn", 6.67, 73.075, 14, 78.925);
    public WalkingObstacle Fence { get; } = new("play-fence", 11.55, 78.87, 2.45, .055);
    public double[] CatchX { get; } = [10.1, 13.35];
    public double CatchZ => 76.25;

    public WalkingObstacle[] GatePosts { get; } =
        [new("play-gate-west", 2.55, 72.2, .045, 0), new("play-gate-east", 6.25, 72.2, .045, 0)];
    public WalkingObstacle[] SwingSupports { get; } =
        [new("swing-west", 2.9, 74.65, .055, .605), new("swing-east", 4, 74.65, .055, .605)];
    public WalkingObstacle[] SlideRails { get; } =
        [new("slide-west", 5.02, 75.025, .05, 1.325), new("slide-east", 5.88, 75.025, .05, 1.325)];
    public WalkingObstacle[] MarketCrates { get; } =
        [new("market-crate-west", -13.3, 61.94, .5, .465), new("market-crate-east", -1.7, 61.94, .5, .465)];
}
