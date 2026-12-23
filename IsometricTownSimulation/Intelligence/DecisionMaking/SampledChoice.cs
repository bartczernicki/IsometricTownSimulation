namespace IsometricTownSimulation.Intelligence.DecisionMaking;

/// <summary>Captures one draw and the winning interval in the original order of eligible sites.</summary>
internal readonly record struct SampledChoice(ChoiceEstimate Choice, double RandomDraw, double IntervalStart, double IntervalEnd);
