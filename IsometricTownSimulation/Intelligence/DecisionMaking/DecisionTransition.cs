namespace IsometricTownSimulation.Intelligence.DecisionMaking;

/// <summary>
/// One change of plan. NewChance is the previous destination's probability in the
/// replacement draw, or null when that evidence is absent.
/// </summary>
public sealed record DecisionTransition(double ElapsedSeconds, string Reason, double? NewChance, bool ChosenAgain);
