namespace IsometricTownSimulation.Transportation.Recovery;

/// <summary>
/// Identifies the current step in a vehicle recovery, from inspection to departure from the workshop.
/// </summary>
internal enum RecoveryStage
{
    Inspect,
    Waiting,
    Responding,
    Hitching,
    Towing,
    Repair,
    Ready,
    Departing
}
