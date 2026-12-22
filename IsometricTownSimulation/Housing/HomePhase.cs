namespace IsometricTownSimulation.Housing;

/// <summary>
/// Identifies where a resident is in the cycle of returning home, resting, and waking up.
/// </summary>
internal enum HomePhase
{
    Away,
    Returning,
    Settling,
    Reading,
    Balcony,
    Asleep,
    Waking
}
