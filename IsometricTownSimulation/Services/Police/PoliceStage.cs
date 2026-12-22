namespace IsometricTownSimulation.Services.Police;

/// <summary>
/// Identifies the stage of an officer’s patrol or response, from dispatch through booking.
/// </summary>
internal enum PoliceStage
{
    Dispatch,
    Outward,
    Patrol,
    Approach,
    Arrest,
    Boarding,
    Return,
    Booking
}
