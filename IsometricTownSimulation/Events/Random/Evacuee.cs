using IsometricTownSimulation.Geometry;

namespace IsometricTownSimulation.Events.Random;

/// <summary>
/// Tracks a resident leaving a burning apartment by stairs or rescue ladder
/// and moving to a safe spot on the sidewalk.
/// </summary>
internal sealed class Evacuee(double start, int floor, int call, Point spot)
{
    internal readonly double Start = start;
    internal readonly int Floor = floor, Call = call;
    internal readonly Point Spot = spot;
    internal string Pose = "evacuate";
    internal double Height = .43;
    internal bool Outside;
}
