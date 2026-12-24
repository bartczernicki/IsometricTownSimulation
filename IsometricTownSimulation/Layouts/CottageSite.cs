using IsometricTownSimulation.Geometry;

namespace IsometricTownSimulation.Layouts;

// Coordinates in the cottage frame run across the porch and out toward
// the street. The same setbacks place the fence, path, and mailbox.
public sealed record CottageSite(string Id, string Family, double X, double Z, int FacingX, int FacingZ)
{
    public double FenceHalfWidth => 5.25;
    public double FenceDepth => 7;
    public double Sidewalk => 13 - TownLayout.SidewalkOffset;
    public double YardOffset => FacingX == 0 ? 6.3 : -Math.Sign(Z) * 7.4;
    public double YardHalfWidth => FacingX == 0 ? .75 : 1;
    internal Point Outward => new(FacingX, FacingZ);
    internal Point Door => Local(0, 4.88);
    internal Point Gate => Local(0, Sidewalk);
    internal Point MailStand => new(20 + TownLayout.SidewalkOffset, Z + (FacingX == 0 ? 2.95 : 1.55));
    internal Point CurbReturn => FacingX == 0 ? MailStand - new Point(0, 1) :
        Local(-Math.Sign(Z) * (FenceHalfWidth + .55), Sidewalk);

    private Point Local(double across, double forward) =>
        new(X + across * FacingZ + forward * FacingX, Z - across * FacingX + forward * FacingZ);

    internal VehicleObstacle Bounds(double left, double right, double rear, double front)
    {
        var a = Local(left, rear);
        var b = Local(right, front);
        return new(Family.ToLowerInvariant(), Math.Min(a.X, b.X), Math.Min(a.Z, b.Z),
            Math.Max(a.X, b.X), Math.Max(a.Z, b.Z));
    }
}
