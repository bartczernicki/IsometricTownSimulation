using IsometricTownSimulation.Geometry;

namespace IsometricTownSimulation.Transportation.Parking;

/// <summary>
/// Describes a parking or service space, its approach and exit, and the vehicle occupying it.
/// </summary>
internal sealed class ParkingBay(int id, int laneId, Point position, Point direction, double offset, bool service, int rackId = -1)
{
    public int Id { get; } = id;
    public int LaneId { get; } = laneId;
    public Point Position { get; } = position;
    public Point Direction { get; } = direction;
    public double Offset { get; } = offset;
    public bool IsService { get; } = service;
    public int RackId { get; } = rackId;
    public bool IsBicycle => RackId >= 0;
    public Point LanePoint => Position - new Point(-Direction.Z, Direction.X) * (Offset - ParkingManager.LaneOffset);
    internal double Transition => IsBicycle ? 2.95 : ParkingManager.BayTransition;
    public Point Approach => LanePoint - Direction * Transition;
    public Point Exit => LanePoint + Direction * (IsTowStand ? 3.6 : Transition);
    public bool IsTowStand { get; init; }
    public double Yaw { get; } = Math.Atan2(direction.X, direction.Z);
    public int CarId = -1;
}
