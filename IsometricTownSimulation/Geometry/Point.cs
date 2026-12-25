namespace IsometricTownSimulation.Geometry;

/// <summary>
/// Represents a position or displacement on the town’s horizontal X–Z plane.
/// </summary>
public readonly record struct Point(double X, double Z)
{
    internal double LengthSquared => X * X + Z * Z;
    public double Length => Math.Sqrt(LengthSquared);
    public Point Normalized
    {
        get
        {
            var length = Length;
            return length < .00001 ? new(0, 0) : this * (1 / length);
        }
    }
    public double Distance(Point other) => (this - other).Length;

    /// <summary>Returns the forward unit vector for a heading in radians measured from positive Z toward positive X.</summary>
    internal static Point FromYaw(double yaw) => new(Math.Sin(yaw), Math.Cos(yaw));

    /// <summary>Computes the dot product. With a unit direction, this gives the signed distance along it.</summary>
    internal double Dot(Point other) => X * other.X + Z * other.Z;

    /// <summary>Returns the signed cross product in the X–Z plane. For a unit direction its magnitude is the lateral distance.</summary>
    internal double Cross(Point other) => X * other.Z - Z * other.X;

    public static Point operator +(Point a, Point b) => new(a.X + b.X, a.Z + b.Z);
    public static Point operator -(Point a, Point b) => new(a.X - b.X, a.Z - b.Z);
    public static Point operator *(Point a, double b) => new(a.X * b, a.Z * b);
}
