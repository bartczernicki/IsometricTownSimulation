using System.Text.Json.Serialization;

namespace IsometricTownSimulation.Intelligence.DecisionMaking;

/// <summary>
/// One resident's commitment from its original trigger to its outcome. Each record carries
/// only the evidence produced by its decision mechanism. Live progress is added at inspection.
/// </summary>
public sealed record DecisionRecord(long DecisionId, [property: JsonRequired] int ResidentId,
    [property: JsonRequired] double SimulationTime, DecisionType DecisionType,
    string Activity, string? DestinationId, string? Destination, DecisionTrigger Trigger,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DecisionTrace? ProbabilisticTrace = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SocialDecisionEvidence? SocialEvidence = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? InterruptedDecisionId = null,
    [property: JsonRequired] DecisionOutcome Outcome = DecisionOutcome.Pending,
    double? OutcomeTime = null, string? OutcomeReason = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CommitmentStatus? Commitment = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RoutineDraw? RoutineDraw { get; init; }

    [JsonIgnore]
    public DecisionTrace? Selection => ProbabilisticTrace ?? RoutineDraw?.Trace;

    // Requested separately when the user expands an individual decision.
    [JsonIgnore]
    public EligibilityTrace? Eligibility { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool HasEligibility { get; init; }

    /// <summary>Priority at the start of the plan. Older histories can lack this evidence.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DecisionPriority? Priority { get; init; }

    /// <summary>True when the physical town controls this assignment and rebuilds it after a reload.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsDuty { get; init; }
}
