namespace IsometricTownSimulation.Intelligence;

internal readonly record struct VehicleSample(int Id, int OwnerId, double X, double Z, double Speed,
    bool Active, bool Parked, bool Broken, string State, double Yaw)
{
    public static VehicleSample From(VehicleObservation source) =>
        new(source.Id, source.OwnerId, source.X, source.Z, source.Speed, source.Active,
            source.Parked, source.Broken, source.State, source.Yaw);
}
