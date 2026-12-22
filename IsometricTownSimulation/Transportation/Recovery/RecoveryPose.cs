namespace IsometricTownSimulation.Transportation.Recovery;

/// <summary>
/// Describes the vehicles, workshop bay, and repair progress shown for a recovery in a snapshot.
/// </summary>
public sealed record RecoveryPose(int VehicleId, int TruckId, int Bay, double Z, string Phase,
    double Door, double Progress);
