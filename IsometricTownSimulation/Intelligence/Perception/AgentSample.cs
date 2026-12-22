namespace IsometricTownSimulation.Intelligence.Perception;

/// <summary>
/// Captures a resident's position and physical state for a simulation step.
/// </summary>
/// <param name="Id">The resident's ID.</param>
/// <param name="X">The resident's X coordinate in the town.</param>
/// <param name="Z">The resident's Z coordinate in the town.</param>
/// <param name="Active">Whether the resident is active in the current population.</param>
/// <param name="Moving">Whether the resident is reported as moving.</param>
/// <param name="Inside">Whether the resident is inside a building.</param>
/// <param name="VehicleId">The occupied vehicle's ID, or <see langword="null"/> when the resident is outside a vehicle.</param>
/// <param name="MotionState">The town's description of the resident's current physical activity.</param>
/// <remarks>
/// The town fills reusable arrays of resident and vehicle samples to avoid allocating
/// observation objects each tick. <see cref="IntelligenceWorld"/> copies the values before
/// the arrays are reused. <see cref="From"/> and <see cref="ToObservation"/> convert between
/// this value and the public <see cref="AgentObservation"/> record.
/// </remarks>
internal readonly record struct AgentSample(int Id, double X, double Z, bool Active, bool Moving,
    bool Inside, int? VehicleId, string MotionState)
{
    public static AgentSample From(AgentObservation source) =>
        new(source.Id, source.X, source.Z, source.Active, source.Moving, source.Inside, source.VehicleId, source.MotionState);

    public AgentObservation ToObservation() => new(Id, X, Z, Active, Moving, Inside, VehicleId, MotionState);
}
