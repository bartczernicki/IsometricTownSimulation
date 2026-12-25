namespace IsometricTownSimulation.Layouts;

public sealed record SignalSite(int Node, double X, double Z, double Offset)
{
    // The shorter posts need extra space beside the workshop turning lane.
    public double WalkPostOffset => 4.15;
    public double SignalPostOffset => 4.4;
}
