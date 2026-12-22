namespace IsometricTownSimulation.Events.Scheduled;

/// <summary>
/// Identifies the driver’s current action from the trip into town to the return journey.
/// The driver repeats the lift, carry, handoff and return steps for each crate.
/// </summary>
internal enum DropStage
{
    Inbound,
    Exit,
    ToBed,
    Lift,
    Carry,
    Handoff,
    Back,
    ToCab,
    Board,
    Outbound
}
