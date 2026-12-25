namespace IsometricTownSimulation.Layouts;

public sealed record BikeRack(int Id, string Name, double X, double Z, double Yaw, BikeSpace[] Spaces)
{
    internal string LockedStatus { get; } = $"Locked at the {Name} rack";

    // The rail runs behind both spaces. Riders still need the paving in front of it.
    public double RailOffset => 1.23;
    public double RailHalfLength => 3.18;
    public double PostRadius => .09;
    internal WalkingObstacle Rail
    {
        get
        {
            var dx = Math.Sin(Yaw);
            var dz = Math.Cos(Yaw);
            return new($"rack-{Id}", X - dz * RailOffset, Z + dx * RailOffset,
                Math.Abs(dx) * RailHalfLength + PostRadius, Math.Abs(dz) * RailHalfLength + PostRadius);
        }
    }
}
