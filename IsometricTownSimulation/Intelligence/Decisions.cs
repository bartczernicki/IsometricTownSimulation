using IsometricTownSimulation.Intelligence.DecisionMaking;

namespace IsometricTownSimulation.Intelligence;

public sealed partial class IntelligenceWorld
{
    /// <summary>Returns the original decision and live commitment, or null when no decision is active.</summary>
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
    public IReadOnlyList<DecisionRecord> GetDecisionHistory(int residentId)
    {
        var m = GetMind(residentId);
        var sampled = m.Memory.SampledDecisions().Select(e => SampleRecord(residentId, e));
        return m.Decisions.History.Read(sampled, Commitment(m));
    }

    private DecisionRecord SampleRecord(int id, MemoryEntry entry)
    {
        var trace = Trace(id, entry);
        var winner = trace.SelectedCandidate;
        var explanation = trace.DecisionSource == DecisionSource.Replanning
            ? "A stronger alternative prompted a new draw after the commitment expired."
            : "The resident sampled a destination from the eligible activities.";
        return new(trace.DecisionId, id, entry.At, DecisionType.ProbabilisticChoice, winner.Activity,
            winner.AffordanceId, winner.DisplayName, new("Softmax selection", explanation, EventId: entry.EventId),
            trace, null, entry.Decision!.Evidence!.InterruptedDecisionId, trace.Outcome, trace.OutcomeTime, trace.OutcomeReason);
    }

    private CommitmentStatus Commitment(Mind m)
    {
        const DecisionType continuing = DecisionType.ContinuedCommitment;
        if (Inspecting?.Invoke(m.Identity.Id) == true)
            return new(continuing, "Roadside inspection", "The journey is on hold while the driver checks the vehicle.", null);
        if (m.Partner is not null)
            return new(continuing, m.Stage, "Both residents agreed to talk.", Math.Max(0, m.CommitmentUntil - now));
        if (m.Decisions.DutyOwner is not null)
        {
            // Assignment intents renew frequently. Their validity horizon is not a deadline for the duty.
            var phase = m.Intent.Travelling ? "Travelling" : m.Intent.Inside ? "Inside" : "On duty";
            return new(continuing, phase, m.Intent.Narrative, null);
        }

        var stage = m.Stage switch
        {
            "Navigate" => "Travelling", "Ready" => "Arrived", "Acquire" => "Collecting tools",
            "Perform" => "At destination", _ => m.Stage
        };
        if (m.CommitmentUntil > now)
            return new(continuing, stage, "The minimum commitment protects this plan.", m.CommitmentUntil - now);
        if (m.Slot is not null)
            return new(continuing, stage, "The resident has a reserved place for this activity.", null);
        if (expanded && m.Goal?.Activity == "assist")
            return new(continuing, stage, "The resident is committed to providing assistance.", null);
        return new(continuing, stage, m.Decisions.Reconsidered
            ? "At the last review, no alternative improved utility by more than 1.4 points."
            : "The plan remains active until the next review.", null);
    }
}
