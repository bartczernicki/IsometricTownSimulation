using IsometricTownSimulation.Employment;
using IsometricTownSimulation.Geometry;
using static IsometricTownSimulation.TownSimulation;

namespace IsometricTownSimulation.Events.Scheduled;

/// <summary>
/// Tracks one shop’s scheduled delivery, including its dispatch time, remaining
/// cargo, driver position and the owner’s progress receiving goods at the door.
/// </summary>
internal sealed class Drop(int owner, string kind, double leadMinutes, string goods)
{
    public readonly TownStaff.Shift Shift = TownStaff.Roster[owner];
    public readonly string Kind = kind, Goods = goods;
    public readonly double DispatchAt = TownStaff.Roster[owner].Start - leadMinutes * TownHoursPerSecond;
    public string Site => Shift.Site;
    public int Owner => Shift.Id;
    public DropStage Stage;
    public int Cargo, Total;
    public double Progress, Phase, Reception, Since;
    public Point Position, Door;
    public double Yaw;

    /// <summary>Begins a new delivery stage and resets progress for its movement or timed action.</summary>
    /// <param name="stage">Next stage of the truck or driver’s delivery.</param>
    /// <param name="now">Elapsed simulation seconds at the transition.</param>
    public void Start(DropStage stage, double now)
    {
        Stage = stage;
        Since = now;
        Progress = 0;
    }
}
