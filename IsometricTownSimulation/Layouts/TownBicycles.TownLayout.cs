namespace IsometricTownSimulation.Layouts;

public sealed partial record TownLayout
{
    public BikeRack[] BikeRacks { get; init; } = [];

    // Center is the coordinate along the street, not a generated bay ID.
    internal static readonly RackPlan[] RackPlans =
    [
        new("Station", 5, 4, -36.6),
        new("Bookshop", 6, 5, -2.5),
        new("Main Street shops", 5, 9, 2.75),
        new("Diner", 9, 10, -4.3),
        new("School and playground", 21, 17, 75.5),
        new("Maple Court", 17, 21, 79.8),
        new("Elm Court", 22, 18, 79.8),
        new("North Elm Court", 27, 23, 100)
    ];
}
