namespace IsometricTownSimulation.Layouts;

public sealed partial record TownLayout
{
    // Each affordance has one reservation per physical place. Approach along a clear aisle,
    // then take the last step to the seat, facing the same direction as the furniture.
    // Bench reservations share a footprint. Each patio chair has its own.
    internal sealed record ActivitySlot(string Id, double X, double Z, double Yaw,
        double ApproachX, double ApproachZ, string? SeatId = null, bool Viewing = false);
}
