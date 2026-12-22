namespace IsometricTownSimulation.Intelligence;

public sealed partial class IntelligenceWorld
{
    internal readonly record struct Approach(int Lane, double Along, double Across, double RequiredWait);
}
