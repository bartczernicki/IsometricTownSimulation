using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Intelligence;

namespace IsometricTownSimulation.Events.Random;

/// <summary>
/// Tracks one group of neighbors from invitation through dispersal, including
/// their meeting place, the announced event, and whether they have shared news.
/// </summary>
internal sealed class Gathering(string title, Point center, double invited)
{
    internal readonly string Title = title;
    internal readonly Point Center = center;
    internal readonly double Invited = invited;
    internal readonly List<Guest> Members = [];
    internal TownEvent? Incident;
    internal bool Shared;
}
