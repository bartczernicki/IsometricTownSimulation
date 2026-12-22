namespace IsometricTownSimulation.Layouts;

public sealed partial record TownLayout
{
    /// <summary>Places a bicycle rack on a directed street segment at a coordinate along that street.</summary>
    internal sealed record RackPlan(string Name, int From, int To, double Center);
}
