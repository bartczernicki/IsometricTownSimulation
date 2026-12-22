using IsometricTownSimulation.Activities;
using IsometricTownSimulation.Layouts;
using IsometricTownSimulation.Venues;

namespace IsometricTownSimulation.Events.Scheduled;

/// <summary>
/// Brings the morning crew to the Daily News to type stories, print the first
/// edition and bundle the papers. Two workers leave after the morning rush,
/// and the remaining staff finish their shift at 2 PM.
/// </summary>
internal static class FirstEdition
{
    private const int Start = 4, End = 14;

    internal static Venue CreateVenue() => new("press", TownLayout.Newsroom, Start, End, Attendance);

    // The compositor and press operators need time to walk to work.
    private static int Attendance(double hour, bool dayCycle)
    {
        if (hour < (dayCycle ? Start - 1 : Start) || hour >= End) return 0;
        return hour < 7 ? 5 : 3;
    }

    internal static string Story(Appointment duty, Visit visit) =>
        visit.Leaving ? "Finishing the morning shift." : duty.Pose switch
        {
            "" => "Heading to the Daily News.",
            "printing" => "Running the morning edition off the press.",
            "typing" => "Typing up a story for the Daily News.",
            _ => "Tying a stack of papers for delivery."
        };
}
