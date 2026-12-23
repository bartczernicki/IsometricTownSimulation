using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Intelligence.DecisionMaking;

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
    internal readonly DecisionTrigger Invitation = new("Neighborhood gathering", title,
        Eligibility: "Available adult walker within ten units on the same side of the road");
    internal readonly List<Guest> Members = [];
    internal TownEvent? Incident;
    internal bool Shared;
}
