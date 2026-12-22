namespace IsometricTownSimulation.Events;

/// <summary>Describes a Saturday scene and its clock window, which may extend past midnight.</summary>
public sealed record DailyScene(string Kind, string Title, double Start, double End, string Where)
{
    public bool Includes(double h) => Start <= End ? h >= Start && h < End : h >= Start || h < End;
}
