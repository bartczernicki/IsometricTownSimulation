namespace IsometricTownSimulation.Layouts;

public sealed record BikeRack(int Id, string Name, double X, double Z, double Yaw, BikeSpace[] Spaces)
{
    internal string LockedStatus { get; } = $"Locked at the {Name} rack";
}
