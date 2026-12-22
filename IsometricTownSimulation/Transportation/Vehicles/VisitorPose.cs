using IsometricTownSimulation.Services.Delivery;

namespace IsometricTownSimulation.Transportation.Vehicles;

/// <summary>
/// Describes a passing car or delivery truck, including its cargo and the driver unloading it.
/// </summary>
public sealed record VisitorPose(int Id, string Kind, int Revision, double X, double Z, double Yaw,
    double Velocity, string Status, string? Site, int Cargo, SupplierPose? Driver, int TotalCargo = 0);
