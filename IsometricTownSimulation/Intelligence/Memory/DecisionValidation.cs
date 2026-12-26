using IsometricTownSimulation.Intelligence.DecisionMaking;

namespace IsometricTownSimulation.Intelligence.Memory;

/// <summary>
/// Checks historical scores, sampling evidence and goal ownership before a saved town
/// is restored. Legacy summaries have no draw and can only be checked against their winner.
/// </summary>
internal static class DecisionValidation
{
    private const double Tolerance = 1e-12;

    /// <summary>
    /// Checks a saved winner against its candidates, probability interval and outcome before restoring the
    /// episode.
    /// </summary>
    /// <param name="entry">Memory entry containing the saved choice.</param>
    /// <param name="goalId">Resident's saved destination key, if any.</param>
    /// <param name="world">Snapshot supplying the time and decision sequence bounds.</param>
    /// <param name="ids">Shared set that records decision IDs and detects duplicates across residents.</param>
    /// <returns>True if the choice and all available sampling evidence are consistent.</returns>
    internal static bool IsValid(MemoryEntry entry, string? goalId, WorldMemory world, HashSet<long> ids)
    {
        var decision = entry.Decision!;
        var candidates = decision.Candidates;
        if (decision.Reason is not { Length: <= 4096 } || decision.Activity is not { Length: <= 4096 } ||
            candidates is not { Count: > 0 and <= MemoryRetention.CandidateLimit } ||
            candidates.Any(c => c is null || c.AffordanceId is not { Length: > 0 and <= 4096 } ||
                c.Activity is not { Length: <= 4096 } || c.Reason is not { Length: <= 4096 } ||
                !double.IsFinite(c.Utility) || c.Probability is not (>= 0 and <= 1))) return false;
        var winner = candidates.FirstOrDefault(c => c.AffordanceId == decision.SelectedAffordanceId);
        if (winner is null || winner.Utility != decision.Utility || winner.Probability != decision.Probability ||
            winner.Activity != decision.Activity) return false;
        if (decision.Evidence is not { } e) return true;

        if (e.DecisionId <= 0 || e.DecisionId > world.DecisionSequence || !ids.Add(e.DecisionId) ||
            e.InterruptedDecisionId is { } prior && (prior <= 0 || prior >= e.DecisionId) ||
            !Enum.IsDefined(e.DecisionSource) || e.DecisionSource == DecisionSource.Routine || !Enum.IsDefined(e.Outcome) ||
            e.Priority is { } priority && !Enum.IsDefined(priority) ||
            !double.IsFinite(e.Temperature) || e.Temperature < ActivitySelection.Temperature(0) ||
            e.Temperature > ActivitySelection.Temperature(3) || e.RandomDraw is not (>= 0 and < 1) ||
            e.IntervalStart is not (>= 0 and <= 1) || e.IntervalEnd is not (>= 0 and <= 1) ||
            e.IntervalStart > e.IntervalEnd || e.RandomDraw < e.IntervalStart - Tolerance ||
            e.RandomDraw > e.IntervalEnd + Tolerance ||
            Math.Abs(e.IntervalEnd - e.IntervalStart - winner.Probability) > Tolerance ||
            candidates.Count != Math.Min(e.CandidateCount, MemoryRetention.CandidateLimit) ||
            e.OtherProbability is not (>= 0 and <= 1) ||
            e.CandidateCount == candidates.Count && e.OtherProbability != 0 ||
            Math.Abs(candidates.Sum(c => c.Probability) + e.OtherProbability - 1) > Tolerance ||
            candidates.Select(c => c.AffordanceId).Distinct().Count() != candidates.Count) return false;

        var previousProbability = 1d;
        foreach (var c in candidates)
        {
            if (c.Distance is not double distance || !double.IsFinite(distance) || distance < 0 ||
                c.UtilityBreakdown is not { } factors || !double.IsFinite(factors.Total) ||
                Math.Abs(factors.Total - c.Utility) > Tolerance * Math.Max(1, Math.Abs(c.Utility)) ||
                c.Probability > previousProbability) return false;
            previousProbability = c.Probability;
        }
        if (e.DrawRank is { } rank)
        {
            if (!RankedDrawValid(candidates, winner, e, rank)) return false;
        }
        else
        {
            // Older saves sampled in ordinal ID order, then ranked the retained choices for display.
            var beforeWinner = 0d;
            foreach (var c in candidates)
                if (StringComparer.Ordinal.Compare(c.AffordanceId, winner.AffordanceId) < 0)
                    beforeWinner += c.Probability;
            if (e.IntervalStart < beforeWinner - Tolerance ||
                e.IntervalStart > beforeWinner + e.OtherProbability + Tolerance) return false;
        }
        if (e.Outcome == DecisionOutcome.Pending)
            return e.OutcomeTime is null && e.OutcomeReason is null &&
                (goalId == winner.AffordanceId || goalId is null && winner.AffordanceId == "general");
        return e.OutcomeTime is { } end && end >= entry.At && end <= world.Elapsed &&
            e.OutcomeReason is { Length: > 0 and <= 4096 };
    }

    // Ranked histories keep either the leading choices or those choices with the last one
    // replaced by the winner. The rank refers to the full distribution before truncation.
    private static bool RankedDrawValid(IReadOnlyList<ChoiceEstimate> candidates, ChoiceEstimate winner,
        DecisionEvidence e, int rank)
    {
        if (rank < 1 || rank > e.CandidateCount) return false;
        var index = Math.Min(rank, candidates.Count) - 1;
        if (candidates[index] != winner) return false;

        var prefix = 0d;
        for (var i = 0; i < candidates.Count; i++)
        {
            if (i > 0 && ActivitySelection.CompareForDraw(candidates[i - 1], candidates[i]) > 0) return false;
            if (i < index) prefix += candidates[i].Probability;
        }

        // Shared endpoints belong to the earlier choice. The final range absorbs rounding error.
        var end = ActivitySelection.RangeEnd(e.IntervalStart, winner.Probability, rank == e.CandidateCount);
        if (e.IntervalEnd != end || e.RandomDraw > end || rank > 1 && e.RandomDraw <= e.IntervalStart) return false;
        if (rank <= candidates.Count)
            return e.IntervalStart == prefix &&
                e.OtherProbability <= (e.CandidateCount - candidates.Count) * candidates[^1].Probability + Tolerance;

        // A winner from the omitted tail splits that tail. Each missing choice before it
        // was at least as probable as the winner, and each choice after it at most as probable.
        var before = rank - candidates.Count;
        var after = e.CandidateCount - rank;
        var massBefore = e.IntervalStart - prefix;
        var massAfter = e.OtherProbability - massBefore;
        return massBefore >= before * winner.Probability - Tolerance &&
            massBefore <= before * candidates[index - 1].Probability + Tolerance &&
            massAfter >= -Tolerance && massAfter <= after * winner.Probability + Tolerance;
    }

    /// <summary>Validates both histories together. A resident can have only one active commitment.</summary>
    /// <param name="resident">Resident whose rule-based records and sampled episodes are being validated.</param>
    /// <param name="world">World snapshot containing this resident.</param>
    /// <param name="ids">Shared ID set, updated with the retained sample and rule-based records.</param>
    /// <returns>True if only the newest commitment can be pending. Routine choices do not replace it.</returns>
    internal static bool HistoryValid(ResidentMemory resident, WorldMemory world, HashSet<long> ids)
    {
        var newest = 0L;
        var pending = 0L;
        bool CheckOrder(long id, DecisionOutcome outcome)
        {
            newest = Math.Max(newest, id);
            if (outcome != DecisionOutcome.Pending) return true;
            if (pending != 0) return false;
            pending = id;
            return true;
        }

        foreach (var entry in resident.Memories)
            if (entry.Decision?.Evidence is { } sample && !CheckOrder(sample.DecisionId, sample.Outcome)) return false;

        // A sampled decision is stored exactly once, either in learned memory or in the archive.
        var retainedCount = resident.RetainedDecision is null ? 0 : 1;
        if (resident.Memories.Count(m => m.Kind == "decision") + retainedCount > MemoryRetention.DecisionLimit ||
            resident.Memories.Count(m => m.Decision?.Evidence is not null) + retainedCount +
                (resident.ArchivedDecisions?.Count ?? 0) > MemoryRetention.DecisionLimit) return false;
        bool ArchivedSampleValid(MemoryEntry entry, long after) =>
            entry is { Kind: "decision", Decision.Evidence: { } e, Text.Length: <= 4096, OtherId: null } &&
            entry.EventId?.Length is not > 4096 && entry.At >= 0 && entry.At <= world.Elapsed &&
            entry.Salience is >= 0 and <= 1 && e.DecisionId > after &&
            IsValid(entry, resident.GoalId, world, ids) && CheckOrder(e.DecisionId, e.Outcome);
        if (resident.ArchivedDecisions is { } archive)
        {
            var previous = 0L;
            foreach (var entry in archive)
            {
                if (!ArchivedSampleValid(entry, previous)) return false;
                previous = entry.Decision!.Evidence!.DecisionId;
            }
        }
        // Older towns saved only the latest sample separately after eviction.
        if (resident.RetainedDecision is { } retained &&
            (resident.ArchivedDecisions is not null || !ArchivedSampleValid(retained, newest))) return false;

        if (resident.Decisions is { } records)
        {
            // Only a still-active commitment can outlive a full window of newer routine choices.
            if (records.Count > DecisionHistory.Limit &&
                (records.Count != DecisionHistory.Limit + 1 || records[0]?.Outcome != DecisionOutcome.Pending)) return false;
            var previous = 0L;
            foreach (var record in records)
            {
                if (record is null || record.ResidentId != resident.Id || record.DecisionId <= previous ||
                    record.DecisionId > world.DecisionSequence || !ids.Add(record.DecisionId) ||
                    record.DecisionType != DecisionType.RoutineChoice && !CheckOrder(record.DecisionId, record.Outcome) ||
                    !RuleValid(record, resident, world)) return false;
                previous = record.DecisionId;
            }
        }
        return pending == 0 || pending == newest;
    }

    /// <summary>Checks a rule-based decision's trigger, timing and outcome against its saved owner.</summary>
    /// <param name="d">Decision record being validated.</param>
    /// <param name="resident">Saved resident supplying partner and goal references.</param>
    /// <param name="world">Snapshot supplying the available resident IDs and elapsed time.</param>
    /// <returns>True if the decision can be restored consistently.</returns>
    private static bool RuleValid(DecisionRecord d, ResidentMemory resident, WorldMemory world)
    {
        if (!Enum.IsDefined(d.DecisionType) || !Enum.IsDefined(d.Outcome) ||
            d.Priority is { } priority && !Enum.IsDefined(priority) ||
            d.DecisionType is DecisionType.ProbabilisticChoice or DecisionType.ContinuedCommitment ||
            d.ProbabilisticTrace is not null || d.Commitment is not null ||
            d.InterruptedDecisionId is { } prior && (prior <= 0 || prior >= d.DecisionId) ||
            d.SimulationTime < 0 || d.SimulationTime > world.Elapsed ||
            d.Activity is not { Length: > 0 and <= 4096 } || d.DestinationId?.Length > 4096 || d.Destination?.Length > 4096 ||
            d.Trigger is not { Rule.Length: > 0 and <= 4096, Explanation.Length: > 0 and <= 4096 } ||
            d.Trigger.StartHour is < 0 or > 24 || d.Trigger.EndHour is < 0 or > 24 ||
            d.Trigger.Eligibility?.Length > 4096 || d.Trigger.EventId?.Length > 4096) return false;
        if ((d.DecisionType == DecisionType.SocialDecision) != (d.SocialEvidence is not null)) return false;
        if (d.DecisionType == DecisionType.RoutineChoice || d.RoutineDraw is not null)
            return d.OutcomeReason is { Length: > 0 and <= 4096 } && d.RoutineDraw?.Valid(d) == true;
        if (d.DecisionType == DecisionType.EligibilityWait)
            return d.HasEligibility && !d.IsDuty && d.Priority == DecisionPriority.Flexible &&
                d.Activity == "wait" && d.DestinationId is null && d.Destination is null &&
                d.Trigger is { Rule: "No activity passed", StartHour: null, EndHour: null, EventId: null, Eligibility: null } &&
                d.Outcome == DecisionOutcome.Completed && d.OutcomeTime == d.SimulationTime &&
                d.OutcomeReason == d.Trigger.Explanation;
        if (d.HasEligibility) return false;
        if (d.SocialEvidence is { } s &&
            (d.IsDuty || s.PartnerId < 0 || s.PartnerId >= world.Capacity || s.PartnerId == resident.Id ||
             s.PartnerName is not { Length: > 0 and <= 4096 } || s.InteractionId <= 0 ||
             s.InteractionId != (s.IsInitiator ? d.DecisionId : d.DecisionId - 1) ||
             s.Willingness is < .01 or > .98 || s.Acceptance is < .01 or > .98 ||
             s.InitiatorDraw < 0 || s.InitiatorDraw > s.Willingness ||
             s.RecipientDraw < 0 || s.RecipientDraw > s.Acceptance)) return false;
        if (d.Outcome != DecisionOutcome.Pending)
            return d.OutcomeTime is { } end && end >= d.SimulationTime && end <= world.Elapsed &&
                d.OutcomeReason is { Length: > 0 and <= 4096 };
        if (d.OutcomeReason is not null || d.OutcomeTime is not null) return false;
        if (d.SocialEvidence is { } partner) return resident.PartnerId == partner.PartnerId;
        if (d.IsDuty) return resident.GoalId is null && resident.PartnerId is null;
        return d.DestinationId is not null && (d.DestinationId == resident.GoalId ||
            d.DestinationId == "general" && resident.GoalId is null);
    }

    /// <summary>
    /// Compares a pending conversation with the other participant's saved interaction and random draws.
    /// </summary>
    /// <param name="left">One resident's saved invitation evidence.</param>
    /// <param name="partner">The other participant's saved decision history.</param>
    /// <returns>True if the pending records agree on the encounter and identify opposite roles.</returns>
    internal static bool Paired(SocialDecisionEvidence left, ResidentMemory partner) =>
        partner.Decisions?.FirstOrDefault(d => d.Outcome == DecisionOutcome.Pending)?.SocialEvidence is { } right &&
        left.InteractionId == right.InteractionId && left.IsInitiator != right.IsInitiator &&
        left.Willingness == right.Willingness && left.Acceptance == right.Acceptance &&
        left.InitiatorDraw == right.InitiatorDraw && left.RecipientDraw == right.RecipientDraw;
}
