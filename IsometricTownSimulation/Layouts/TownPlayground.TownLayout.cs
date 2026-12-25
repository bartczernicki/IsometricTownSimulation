namespace IsometricTownSimulation.Layouts;

public sealed partial record TownLayout
{
    public PlaygroundLayout? Playground => RoadZ.Length > 4 ? PlaygroundLayout.District : null;

    // Walkers can cross the lawn and enter the equipment from the aisles.
    // Only the three raised sides of the sandbox block a child's approach.
    internal static readonly WalkingObstacle[] PlaygroundObstacles =
    [
        PlaygroundLayout.District.Memorial, PlaygroundLayout.District.Fence,
        .. PlaygroundLayout.District.GatePosts, .. PlaygroundLayout.District.SwingSupports,
        .. PlaygroundLayout.District.SlideRails, .. PlaygroundLayout.District.MarketCrates,
        new("sandbox-west", 2.8, 78, .075, .75),
        new("sandbox-east", 6, 78, .075, .75),
        new("sandbox-back", 4.4, 78.675, 1.675, .075)
    ];
}
