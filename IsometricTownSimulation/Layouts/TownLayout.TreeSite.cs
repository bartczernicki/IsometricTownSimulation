namespace IsometricTownSimulation.Layouts;

public sealed partial record TownLayout
{
    // Only fixed plantings can be shared with navigation. Random verge trees
    // can be omitted by the scenery builder.
    public sealed record TreeSite(double X, double Z, double Height);
}
