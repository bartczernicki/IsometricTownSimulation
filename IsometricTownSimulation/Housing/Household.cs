using IsometricTownSimulation.Transportation.Commuting;

namespace IsometricTownSimulation.Housing;

/// <summary>
/// Tracks a resident’s assigned building, door, daily routine, and commute. Overnight hours
/// continue past midnight, with midnight at 24 and 6 AM at 30.
/// </summary>
internal sealed class Household
{
    public required int Door;
    public required int Building;
    public required double Return, Bed, Rise, Leave, FirstLeave;
    public HomePhase Phase;
    public double Changed, NextOutside, Departure;
    public int Rail = -1;
    public bool AtDoor, FinishCrossing, Hangover;
    public Commute? Commute;
}
