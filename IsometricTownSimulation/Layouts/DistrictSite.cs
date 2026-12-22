namespace IsometricTownSimulation.Layouts;

public sealed record DistrictSite(string Id, double X, double Z, int FacingX = 0, int FacingZ = 1,
    double Width = 0, double Depth = 0);
