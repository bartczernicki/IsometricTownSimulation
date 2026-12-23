namespace IsometricTownSimulation.Intelligence.DecisionMaking;

/// <summary>Explains why a resident is continuing, with seconds remaining only for a known elapsed-time deadline.</summary>
public sealed record CommitmentStatus(DecisionType Type, string Phase, string Reason, double? RemainingSeconds);
