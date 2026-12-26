using IsometricTownSimulation.Intelligence;

namespace IsometricTownSimulation.Transportation.Commuting;

/// <summary>
/// Tracks a resident’s work trip, shift, and parking assignments for the outbound and return journeys.
/// </summary>
internal sealed class Commute(double departure, ScheduleEntry shift, int workplace)
{
    public readonly double Departure = departure;
    internal double DelayHours;
    internal double BreakUntil;
    public readonly ScheduleEntry Shift = shift;
    public readonly int Workplace = workplace;
    public CommutePhase Phase;
    public AgentIntent? Intent;
    public int HomeBay = -1, WorkBay = -1;
    internal bool RebuildAfterSeek;
}
