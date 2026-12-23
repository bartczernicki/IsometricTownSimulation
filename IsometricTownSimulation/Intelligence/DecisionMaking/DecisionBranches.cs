namespace IsometricTownSimulation.Intelligence.DecisionMaking;

/// <summary>The strongest alternative and combined remaining options from a single draw.</summary>
public sealed record DecisionBranches(ChoiceEstimate? Rival, int OtherCount, double OtherProbability);
