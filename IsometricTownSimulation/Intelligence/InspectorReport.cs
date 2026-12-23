using System.Text.Json.Serialization;
using IsometricTownSimulation.Intelligence.DecisionMaking;

namespace IsometricTownSimulation.Intelligence;

public sealed record InspectorReport(string Id, string Name, string Occupation, string Behavior, string Reasoning,
    IReadOnlyList<InspectorSection> Sections, string? Destination = null, string[]? RecentMemories = null,
    string? StoryReason = null, string? HomeRoutine = null)
{
    /// <summary>Newest commitments from all decision mechanisms for the resident graph or detailed inspection.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<DecisionRecord>? DecisionHistory { get; init; }

    /// <summary>The active commitment with its original evidence and current progress.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DecisionRecord? CurrentDecision => DecisionHistory?.FirstOrDefault(d => d.Outcome == DecisionOutcome.Pending);

    /// <summary>Live estimates for the next free choice, separate from the resident's recorded decisions.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DecisionForecast? Forecast { get; init; }
}
