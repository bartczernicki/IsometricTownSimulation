namespace IsometricTownSimulation.Intelligence.DecisionMaking;

/// <summary>Describes live progress. Travel estimates are separate from the commitment's remaining protection.</summary>
public sealed record CommitmentStatus(DecisionType Type, string Phase, string Reason, double? RemainingSeconds,
    double? TravelSeconds = null, double? Progress = null);
