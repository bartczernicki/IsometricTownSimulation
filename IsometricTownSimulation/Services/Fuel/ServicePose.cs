namespace IsometricTownSimulation.Services.Fuel;

/// <summary>
/// Describes the vehicle, attendant, pump location, and progress of a fuel stop.
/// </summary>
public sealed record ServicePose(int VehicleId, int AttendantId, double PumpX, string Phase, double Progress);
