namespace IsometricTownSimulation.Geometry;

/// <summary>
/// Represents a position or displacement on the town’s horizontal X–Z plane.
/// </summary>
public readonly record struct Point(double X, double Z)
{
    public double Length => Math.Sqrt(X * X + Z * Z);
    public Point Normalized => Length < .00001 ? new(0, 0) : this * (1 / Length);
    public double Distance(Point other) => (this - other).Length;
    public static Point operator +(Point a, Point b) => new(a.X + b.X, a.Z + b.Z);
    public static Point operator -(Point a, Point b) => new(a.X - b.X, a.Z - b.Z);
    public static Point operator *(Point a, double b) => new(a.X * b, a.Z * b);
}
