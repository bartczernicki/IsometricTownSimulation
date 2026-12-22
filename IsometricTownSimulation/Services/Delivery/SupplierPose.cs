namespace IsometricTownSimulation.Services.Delivery;

/// <summary>
/// Describes a delivery driver’s movement and progress unloading cargo at the receiving door.
/// </summary>
public sealed record SupplierPose(int Owner, double X, double Z, double Yaw, string Action,
    double Progress, double Phase, double Reception, double DoorX, double DoorZ);
