using System.Text.Json.Serialization;
using IsometricTownSimulation.Intelligence.DecisionMaking;

namespace IsometricTownSimulation.Intelligence;

/// <summary>A resident's bounded, probability-ranked snapshot of one activity choice.</summary>
public sealed record DecisionMemory(string SelectedAffordanceId, string Activity, double Utility, double Probability,
    string Reason, IReadOnlyList<ChoiceEstimate> Candidates)
{
    /// <summary>Older version 2 histories lack the original draw and outcome.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DecisionEvidence? Evidence { get; init; }
}
