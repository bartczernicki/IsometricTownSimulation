using System.Text.Json.Serialization;
using IsometricTownSimulation.Intelligence.DecisionMaking;

namespace IsometricTownSimulation.Intelligence;

/// <summary>
/// Captures a candidate's score and selection probability. Older histories may lack
/// the original distance and individual utility contributions.
/// </summary>
public sealed record ChoiceEstimate(string AffordanceId, string Activity, double Utility, double Probability, string Reason)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public UtilityBreakdown? UtilityBreakdown { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Distance { get; init; }

    /// <summary>The destination name resolved for a detailed inspection.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DisplayName { get; init; }
}
