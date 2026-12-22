using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Layouts;

namespace IsometricTownSimulation.Venues;

/// <summary>Tracks a resident’s route to a venue station, time there, and departure.</summary>
internal sealed class Visit(Venue venue, int slot)
{
    public readonly Venue Building = venue;
    public readonly TownLayout.Station Station = venue.Stations[slot];
    public readonly Point[] Route = venue.Route(slot);
    public int Leg;
    public bool Leaving;
    public int Drinks;
    public bool? ClosingUnsteady;
    public bool StagedClosing;
    public double SleepDuration;
    public double ServedAt = -1, FinishedAt = -1, LeaveAt = -1;
}
