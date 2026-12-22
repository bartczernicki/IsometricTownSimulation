namespace IsometricTownSimulation.Employment;

/// <summary>
/// Defines the regular staff roster. Shifts include opening and closing duties outside visiting hours.
/// </summary>
internal static partial class TownStaff
{
    public const int Carrier = 11, Publican = 16, Hardware = 19, Diner = 23, Market = 38;

    internal static readonly Dictionary<int, Shift> Roster = new()
    {
        [Carrier] = new(Carrier, "post", 9, 16, 8.25),
        [Market] = new(Market, "market", 5, 16, 4.25),
        [Hardware] = new(Hardware, "hardware", 6, 16, 4.75),
        [Diner] = new(Diner, "diner", 5, 16, 4.25),
        [Publican] = new(Publican, "tavern", 16, 3.5, 15)
    };

    internal static bool HasOwner(string site, int population) =>
        Roster.Values.Any(shift => shift.Id < population && shift.Site == site && shift.Id != Carrier);
}
