using IsometricTownSimulation.Geometry;

namespace IsometricTownSimulation.Transportation.Roads;

internal sealed partial class Route
{
    /// <summary>
    /// Records a point along a route and the motion that brought the vehicle there.
    /// </summary>
    private readonly record struct Sample(Point Point, double Distance, Point Delta, double Yaw, bool Reversing);
}
