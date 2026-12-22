namespace IsometricTownSimulation.Employment;

internal static partial class TownStaff
{
    /// <summary>
    /// Defines a staff member’s workplace, shift hours, and departure time, including overnight shifts.
    /// </summary>
    internal sealed record Shift(int Id, string Site, double Start, double End, double Leave)
    {
        public bool Active(double hour, bool includeCommute) => Start > End
            ? hour >= (includeCommute ? Leave : Start) || hour < End
            : hour >= (includeCommute ? Leave : Start) && hour < End;
    }
}
