namespace IsometricTownSimulation.Transportation.Commuting;

/// <summary>
/// Identifies the current part of a resident’s round trip between home and work.
/// </summary>
internal enum CommutePhase
{
    Waiting,
    Outbound,
    Working,
    Returning,
    Finished
}
