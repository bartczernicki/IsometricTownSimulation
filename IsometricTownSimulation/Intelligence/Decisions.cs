using IsometricTownSimulation.Intelligence.DecisionMaking;

namespace IsometricTownSimulation.Intelligence;

public sealed partial class IntelligenceWorld
{
    /// <summary>Read retained Step 1 evidence without evaluating choices or changing random streams.</summary>
    public EligibilityTrace? GetEligibility(int residentId, long decisionId)
    {
        var m = GetMind(residentId);
        foreach (var entry in m.Memory.SampledDecisions())
            if (entry.Decision!.Evidence is { } evidence && evidence.DecisionId == decisionId)
                return evidence.Eligibility;
        return m.Decisions.History.EligibilityFor(decisionId);
    }

    /// <summary>Combines the original decision evidence with the resident's current commitment.</summary>
    /// <param name="residentId">ID of the resident whose active plan to inspect.</param>
    /// <returns>The pending decision with current progress, or <see langword="null"/> if none is pending.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="residentId"/> is outside the resident registry.</exception>
    public DecisionRecord? GetCurrentDecision(int residentId)
    {
        var m = GetMind(residentId);
        var current = m.Decisions.History.Pending;
        if (current is null && m.Memory.ActiveDecisionId is { } id)
        {
            var sample = m.Memory.SampledDecisions().First(e => e.Decision!.Evidence!.DecisionId == id);
            current = SampleRecord(residentId, sample);
        }
        return current is null ? null : current with { Commitment = Commitment(m) };
    }

    /// <summary>
    /// Returns the most recent 16 commitments across all decision types, newest first.
    /// Reading this history never re-evaluates a goal or consumes a resident's random stream.
    /// </summary>
    /// <param name="residentId">ID of the resident whose recorded decisions to combine.</param>
    /// <returns>The merged history with live progress attached to any active decision.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="residentId"/> is outside the resident registry.</exception>
    public IReadOnlyList<DecisionRecord> GetDecisionHistory(int residentId)
    {
        var m = GetMind(residentId);
        var sampled = m.Memory.SampledDecisions().Select(e => SampleRecord(residentId, e));
        return m.Decisions.History.Read(sampled, Commitment(m));
    }

    /// <summary>
    /// Builds a decision history record from the original draw and retained choice evidence.
    /// </summary>
    /// <param name="id">ID of the resident who made the choice.</param>
    /// <param name="entry">Episode containing the sampled choice and evidence.</param>
    /// <returns>Decision with its original cause, destination, priority and outcome.</returns>
    private DecisionRecord SampleRecord(int id, MemoryEntry entry)
    {
        var trace = Trace(id, entry);
        var winner = trace.SelectedCandidate;
        var explanation = trace.DecisionSource == DecisionSource.Replanning
            ? DecisionTrigger.ReplanningExplanation
            : "The resident sampled a destination from the eligible activities.";
        return new(trace.DecisionId, id, entry.At, DecisionType.ProbabilisticChoice, winner.Activity,
            winner.AffordanceId, winner.DisplayName, new("Softmax selection", explanation, EventId: entry.EventId),
            trace, null, entry.Decision!.Evidence!.InterruptedDecisionId, trace.Outcome, trace.OutcomeTime, trace.OutcomeReason)
            {
                Priority = entry.Decision.Evidence.Priority,
                Eligibility = entry.Decision.Evidence.Eligibility,
                HasEligibility = entry.Decision.Evidence.HasEligibility
            };
    }

    /// <summary>
    /// Explains why a plan is still active and estimates remaining travel or activity progress when
    /// available.
    /// </summary>
    /// <param name="m">Resident whose physical state and plan determine the current stage.</param>
    /// <returns>The stage, reason and applicable time or progress estimates.</returns>
    private CommitmentStatus Commitment(Mind m)
    {
        const DecisionType continuing = DecisionType.ContinuedCommitment;
        if (!m.OnDuty && Inspecting?.Invoke(m.Identity.Id) == true)
            return new(continuing, "Roadside inspection", "The journey is on hold while the driver checks the vehicle.", null);
        if (m.Partner is not null)
            return new(continuing, m.Stage, "Both residents agreed to talk.", Math.Max(0, m.CommitmentUntil - now));
        var travel = m.Intent.Travelling ? RemainingTravel(m) : null;
        double? progress = m.Stage == "Perform" ? m.Intent.ActionProgress :
            m.InitialTravel is > 0 && travel.HasValue ? Math.Clamp(1 - travel.Value / m.InitialTravel.Value, 0, 1) : null;
        if (m.Decisions.DutyOwner is not null)
        {
            // Assignment intents renew frequently. Their validity horizon is not a deadline for the duty.
            var phase = m.Intent.Travelling ? "Travelling" : m.Intent.Inside ? "Inside" : "On duty";
            return new(continuing, phase, m.Intent.Narrative, null, travel, progress);
        }

        var stage = m.Stage switch
        {
            "Navigate" => "Travelling", "Ready" => "Arrived", "Acquire" => "Collecting tools",
            "Perform" => "At destination", _ => m.Stage
        };
        double? remaining = m.CommitmentUntil > now ? m.CommitmentUntil - now : null;
        var reason = m switch
        {
            { Decisions.Priority: DecisionPriority.Critical } => "Providing emergency help takes priority over other plans.",
            { Goal.Activity: "assist" } when expanded => "The resident has committed to helping.",
            { Stage: "Perform" } => "The resident is finishing this activity.",
            { Decisions.Priority: DecisionPriority.Important } when ObservationOf(m.Identity.Id) is { } o && MakingProgress(m, o)
                => "The trip is on track. Only an urgent need or a deadline can change this plan.",
            _ when remaining.HasValue => "The resident is giving this plan time before reconsidering.",
            { Decisions.Reconsidered: true } => "The last review found no better option worth switching to.",
            { Slot: not null } => "The resident has a reserved place for this activity.",
            _ => "The plan remains active until the next review."
        };
        return new(continuing, stage, reason, remaining, travel, progress);
    }
}
