namespace IsometricTownSimulation.Layouts;

public sealed partial record TownLayout
{
    public sealed record TreeSite(double X, double Z, double Height)
    {
        // Only the trunk is solid. The grass circle and canopy don't block feet.
        public double TrunkRadius => Height * .064;
        internal WalkingObstacle Trunk => new("tree", X, Z, TrunkRadius, 0);
    }
}
