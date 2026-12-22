using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Venues;

namespace IsometricTownSimulation.Activities;

/// <summary>Tracks a patron’s walk home from Ott’s Bar and any stops to recover along the way.</summary>
internal sealed class NightWalk(Visit visit, bool ordinarySickness, int firstRest)
{
    public readonly int CompletedRounds = visit.Drinks;
    public readonly bool Staged = visit.StagedClosing;
    public readonly bool FromClosing = visit.ClosingUnsteady.HasValue;
    public readonly double SleepDuration = visit.SleepDuration;
    public readonly int FirstRest = firstRest;
    public bool Severe => SleepDuration > 0;
    public NightStop NextStop = visit.SleepDuration > 0 || ordinarySickness ? NightStop.Sick : NightStop.None;
    public bool Marked, PastNoon;
    public double Outside = -1, Stopped = -1;
    public Point? Curb;
}
