namespace IsometricTownSimulation.Intelligence.Perception;

/// <summary>
/// Captures a vehicle's position, motion, ownership and condition for one simulation step.
/// The town can reuse its sample array without allocating a <see cref="VehicleObservation"/>
/// for every vehicle on each step.
/// </summary>
internal readonly record struct VehicleSample(int Id, int OwnerId, double X, double Z, double Speed,
    bool Active, bool Parked, bool Broken, string State, double Yaw)
{
    public static VehicleSample From(VehicleObservation source) =>
        new(source.Id, source.OwnerId, source.X, source.Z, source.Speed, source.Active,
            source.Parked, source.Broken, source.State, source.Yaw);
}
