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
    /// Detects an hour boundary during normal playback. On startup or after a clock
    /// change, a display starts only when the clock lands exactly on the hour.
    /// </summary>
    /// <param name="previousTime">The previous town time in hours, or <see langword="null"/> for the first sample.</param>
    /// <param name="previousElapsed">The elapsed simulation seconds at the previous sample.</param>
    /// <param name="time">The new town time in hours.</param>
    /// <param name="elapsed">The elapsed simulation time in seconds.</param>
    /// <param name="clockChanged">Whether the town clock was explicitly set, even to the same hour.</param>
    /// <returns>Eight seconds to start, zero to cancel, or <see langword="null"/> to keep the current display.</returns>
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
