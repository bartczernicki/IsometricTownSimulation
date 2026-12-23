using System.Text.Json.Serialization;

namespace IsometricTownSimulation.Intelligence.DecisionMaking;

/// <summary>Records the rule that fired, with its original town hours, incident or eligibility conditions.</summary>
public sealed record DecisionTrigger(string Rule, string Explanation,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? StartHour = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? EndHour = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? EventId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Eligibility = null)
{
    internal const string ReplanningExplanation = "A stronger alternative prompted a new draw after the commitment expired.";
}
