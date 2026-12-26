using System.Text.Json.Serialization;

namespace IsometricTownSimulation.Intelligence.DecisionMaking;

/// <summary>
/// Explains one resident's actual softmax draw. Candidates retain their original probabilities
/// in descending order, with the winner always included. OtherProbability is the combined
/// mass of omitted alternatives, which may have occupied several separate intervals.
/// </summary>
/// <remarks>
/// The winning interval uses the original sampling order. Its upper endpoint belongs to
/// the earlier candidate at a shared boundary. The first interval also includes zero.
/// </remarks>
public sealed record DecisionTrace(long DecisionId, int ResidentId, double SimulationTime, DecisionSource DecisionSource,
    IReadOnlyList<ChoiceEstimate> Candidates, int CandidateCount, double Temperature, double RandomDraw,
    double IntervalStart, double IntervalEnd, string SelectedAffordanceId, double OtherProbability,
    DecisionOutcome Outcome, double? OutcomeTime, string? OutcomeReason)
{
    /// <summary>One-based position of the winner before trimming. Null preserves the original ID order of older draws.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? DrawRank { get; init; }

    /// <summary>The actual choice, which can differ from the most probable candidate.</summary>
    [JsonIgnore]
    public ChoiceEstimate SelectedCandidate => Candidates.First(c => c.AffordanceId == SelectedAffordanceId);
}
