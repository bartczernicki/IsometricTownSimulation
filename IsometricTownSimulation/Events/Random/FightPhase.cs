namespace IsometricTownSimulation.Events.Random;

/// <summary>
/// Tracks a fight from the participants taking their places through the exchange,
/// a possible knockout and recovery, and the end of the confrontation.
/// </summary>
internal enum FightPhase { Waiting, Exchange, Down, Recovery, Finished }
