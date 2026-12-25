namespace IsometricTownSimulation.Events;

/// <summary>Describes a Saturday scene and its clock window, which may extend past midnight.</summary>
public sealed record DailyScene(string Kind, string Title, double Start, double End, string Where)
{
    /// <summary>
    /// Tests the scene's clock window, including windows that extend past midnight.
    /// </summary>
    /// <param name="h">The current town time in fractional hours on the 24-hour clock.</param>
    /// <returns><see langword="true"/> from the start hour up to, but excluding, the end hour.</returns>
    public bool Includes(double h) => Start <= End ? h >= Start && h < End : h >= Start || h < End;
}
