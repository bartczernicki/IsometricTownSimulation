using IsometricTownSimulation.Layouts;
using IsometricTownSimulation.Venues;

namespace IsometricTownSimulation.Events.Scheduled;

/// <summary>
/// Fills the dance studio for the afternoon swing class. On a running clock,
/// partners leave early enough to reach their places before the lesson begins.
/// The class ends at 3 PM and the dancers leave through the studio aisle.
/// </summary>
internal static class DanceClass
{
    private const int Start = 14, End = 15;

    internal static Venue CreateVenue() => new("studio", TownLayout.Studio, Start, End, Attendance);

    private static int Attendance(double hour, bool dayCycle) =>
        hour >= (dayCycle ? Start - 1 : Start) && hour < End ? TownLayout.Studio.Length : 0;

    internal static string Story(bool arrived) =>
        arrived ? "Practicing swing steps at the dance studio." : "Heading to dance class.";
}
