using System.Text.Json.Serialization;

namespace IsometricTownSimulation.Intelligence.DecisionMaking;

/// <summary>Records the rule that fired, with its original town hours, incident or eligibility conditions.</summary>
public sealed record DecisionTrigger(string Rule, string Explanation,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? StartHour = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? EndHour = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? EventId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Eligibility = null);
