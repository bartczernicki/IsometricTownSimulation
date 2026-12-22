namespace IsometricTownSimulation.Intelligence;

public sealed record ScheduleEntry(double StartHour, double EndHour, string Activity, double Importance)
{
    internal bool AppliesTo(string activity, double hour) => Activity == activity && InHours(hour, StartHour, EndHour);

    // Both scheduled activities and venue hours can span midnight.
    internal static bool InHours(double value, double opens, double closes) =>
        opens <= closes ? value >= opens && value < closes : value >= opens || value < closes;
}
