namespace IsometricTownSimulation.Intelligence.DecisionMaking;

/// <summary>Captures a draw, its interval and the one-based rank before history is trimmed.</summary>
internal readonly record struct SampledChoice(ChoiceEstimate Choice, double RandomDraw, double IntervalStart, double IntervalEnd, int DrawRank);
