using IsometricTownSimulation.Geometry;

namespace IsometricTownSimulation.Layouts;

public sealed partial record TownLayout
{
    /// <summary>Locates a delivery curb and the junctions a truck follows on arrival and departure.</summary>
    internal sealed record LoadingStop(string Site, Point Curb, int[] Approach, int[] Departure);
}
