using System.Text.Json.Serialization;

namespace IsometricTownSimulation.Intelligence.DecisionMaking;

/// <summary>
/// Stores the sampling and outcome data for a decision episode. The episode already
/// holds the time, selected site and retained candidates, so each is saved only once.
/// </summary>
public sealed record DecisionEvidence(
    [property: JsonRequired] long DecisionId,
    [property: JsonRequired] DecisionSource DecisionSource,
    [property: JsonRequired] int CandidateCount,
    [property: JsonRequired] double Temperature,
    [property: JsonRequired] double RandomDraw,
    [property: JsonRequired] double IntervalStart,
    [property: JsonRequired] double IntervalEnd,
    [property: JsonRequired] double OtherProbability,
    [property: JsonRequired] DecisionOutcome Outcome = DecisionOutcome.Pending,
    double? OutcomeTime = null, string? OutcomeReason = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? InterruptedDecisionId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DecisionPriority? Priority = null)
{
    // Requested separately when the user expands an individual decision.
    [JsonIgnore]
    public EligibilityTrace? Eligibility { get; init; }

    // Distinguishes legacy samples from a damaged save that lost the separate Step 1 archive.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool HasEligibility { get; init; }

    /// <summary>One-based probability rank in the full draw. Absent on older destination-ID draws.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? DrawRank { get; init; }
}
