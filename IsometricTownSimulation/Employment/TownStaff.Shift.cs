namespace IsometricTownSimulation.Employment;

internal static partial class TownStaff
{
    /// <summary>
    /// Defines a staff member’s workplace, shift hours, and departure time, including overnight shifts.
    /// </summary>
    internal sealed record Shift(int Id, string Site, double Start, double End, double Leave)
    {
        /// <summary>Checks a shift window, including shifts that end after midnight.</summary>
        /// <param name="hour">Time of day in decimal town hours.</param>
        /// <param name="includeCommute">Whether the window begins at departure from home instead of the shift start.</param>
        /// <returns>True from the selected start time up to, but excluding, the end of the shift.</returns>
        public bool Active(double hour, bool includeCommute) => Start > End
            ? hour >= (includeCommute ? Leave : Start) || hour < End
            : hour >= (includeCommute ? Leave : Start) && hour < End;
    }
}
