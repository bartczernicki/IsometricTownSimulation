namespace IsometricTownSimulation.Intelligence;

/// <summary>
/// Reports current world counts and cumulative decision-making and social activity
/// from <see cref="IntelligenceWorld.Metrics"/>.
/// </summary>
/// <param name="ActiveResidents">Resident observations marked active in the current step.</param>
/// <param name="VehicleOwners">Registered residents assigned a vehicle, including inactive residents.</param>
/// <param name="CognitiveUpdates">Scheduled resident cognition updates counted so far.</param>
/// <param name="PlannerExpansions">Search nodes expanded across goal-oriented action planning runs.</param>
/// <param name="PerceptionCandidates">Nearby resident samples examined across perception passes.</param>
/// <param name="Conversations">Accepted one-to-one invitations and group news exchanges recorded so far.</param>
/// <param name="Reservations">Current reservations across all activity opportunities.</param>
/// <param name="Memories">Memory entries currently retained across all residents.</param>
/// <param name="Relationships">Relationship entries currently stored by all residents. Each resident's entry is counted separately.</param>
/// <param name="KnownInformation">Known event entries currently stored across all residents.</param>
/// <param name="UnresolvedEvents">Town events currently awaiting resolution.</param>
public sealed record IntelligenceMetrics(int ActiveResidents, int VehicleOwners, long CognitiveUpdates,
    long PlannerExpansions, long PerceptionCandidates, int Conversations, int Reservations, int Memories,
    int Relationships, int KnownInformation, int UnresolvedEvents);
