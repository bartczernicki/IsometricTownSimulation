namespace IsometricTownSimulation.Events.Scheduled;

/// <summary>
/// Starts an eight-second water display at the Founders’ Fountain when the
/// town clock crosses an hour or is set to an exact hour. The display uses
/// elapsed simulation time and runs just once when the clock is held.
/// </summary>
internal static class Fountain
{
    private const double Duration = 8;

    /// <summary>
    /// Returns the duration of a new display, zero to cancel a display after
    /// a clock jump, or null to leave the current display unchanged.
    /// </summary>
    internal static double? DisplayDuration(double? previousTime, double previousElapsed,
        double time, double elapsed, bool clockChanged)
    {
        var hour = time % 24;
        if (previousTime is not { } previous || clockChanged || elapsed < previousElapsed ||
            (elapsed == previousElapsed && hour != previous % 24))
            return double.IsInteger(hour) ? Duration : 0;

        return Math.Floor(hour) != Math.Floor(previous % 24) ? Duration : null;
    }
}
