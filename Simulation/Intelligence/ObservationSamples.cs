namespace Americana.Simulation.Intelligence;

// Public observations can outlive a step. The town instead fills arrays of
// values so that moving a resident or car doesn't allocate a new object. The
// brain copies each value before the town reuses its array on the next tick.
internal readonly record struct AgentSample(int Id, double X, double Z, bool Active, bool Moving,
    bool Inside, int? VehicleId, string MotionState)
{
    public static AgentSample From(AgentObservation source) =>
        new(source.Id, source.X, source.Z, source.Active, source.Moving, source.Inside, source.VehicleId, source.MotionState);

    public AgentObservation ToObservation() => new(Id, X, Z, Active, Moving, Inside, VehicleId, MotionState);
}

internal readonly record struct VehicleSample(int Id, int OwnerId, double X, double Z, double Speed,
    bool Active, bool Parked, bool Broken, string State, double Yaw)
{
    public static VehicleSample From(VehicleObservation source) =>
        new(source.Id, source.OwnerId, source.X, source.Z, source.Speed, source.Active,
            source.Parked, source.Broken, source.State, source.Yaw);
}
