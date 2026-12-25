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

    /// <summary>
    /// Opens every studio position for class, allowing an extra hour for travel on a running clock.
    /// </summary>
    /// <param name="hour">The current town time in fractional hours on the 24-hour clock.</param>
    /// <param name="dayCycle">Whether the town clock is advancing.</param>
    /// <returns>The number of dancers to schedule, or zero outside the class and travel window.</returns>
    private static int Attendance(double hour, bool dayCycle) =>
        hour >= (dayCycle ? Start - 1 : Start) && hour < End ? TownLayout.Studio.Length : 0;

    internal static string Story(bool arrived) =>
        arrived ? "Practicing swing steps at the dance studio." : "Heading to dance class.";
}
