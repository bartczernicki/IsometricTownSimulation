using IsometricTownSimulation.Intelligence.Memory;

namespace IsometricTownSimulation.Intelligence.DecisionMaking;

/// <summary>
/// Coordinates one resident's commitments. Physical controllers identify a duty by its
/// owner across intent refreshes. Sampled choices keep their original memory evidence.
/// </summary>
internal sealed class DecisionLifecycle(int residentId, MemoryRetention memory)
{
    internal DecisionHistory History { get; } = new();
    internal RoutineState Routines { get; private set; } = new();
    internal RoutineState SaveRoutines() => Routines.Copy();
    internal void LoadRoutines(RoutineState? saved) => Routines = saved?.Copy() ?? new() { Partial = true };

    // A momentary choice does not interrupt the duty during which it was made.
    internal void RecordRoutine(DecisionRecord record)
    {
        Routines.RoutineDraws++;
        History.Add(record);
    }
    internal DecisionPriority Priority => History.Pending?.Priority ?? memory.ActivePriority ?? DecisionPriority.Flexible;
    internal object? DutyOwner { get; private set; }
    internal bool Reconsidered { get; set; }
    private long? displacedId;
    private double displacedAt;

    /// <summary>
    /// Ends any pending decision and links the new plan to a decision displaced at the same
    /// simulation time, even when the previous controller released its duty in a separate call.
    /// </summary>
    /// <param name="now">Current elapsed simulation time in seconds.</param>
    /// <returns>The displaced decision ID, or <see langword="null"/> when no replacement link applies.</returns>
    private long? BeginCommitment(double now)
    {
        // A new commitment always supersedes a pending one, regardless of its source.
        End(now, DecisionOutcome.Interrupted, "Another activity took priority.");
        var id = now == displacedAt ? displacedId : null;
        displacedId = null;
        Reconsidered = false;
        return id;
    }

    /// <summary>
    /// Replaces the current commitment and preserves the sampled evidence in the resident's memory.
    /// </summary>
    /// <param name="now">Current elapsed simulation time in seconds.</param>
    /// <param name="id">Town-wide ID assigned to this decision.</param>
    /// <param name="source">Whether this draw began a free choice or replaced an earlier plan.</param>
    /// <param name="temperature">Softmax temperature used for this selection.</param>
    /// <param name="sample">Selected candidate, random draw and winning interval.</param>
    /// <param name="choices">All candidates scored for this draw, including any later omitted from history.</param>
    /// <param name="reason">Explanation recorded with the selection.</param>
    /// <param name="eventId">ID of the incident behind the choice, if any.</param>
    /// <param name="priority">Protection against later interruptions, determined at acceptance.</param>
    /// <param name="eligibility">Recorded conditions before scoring, when available.</param>
    internal void BeginSample(double now, long id, DecisionSource source, double temperature,
        SampledChoice sample, List<ChoiceEstimate> choices, string reason, string? eventId, DecisionPriority priority,
        EligibilityTrace? eligibility = null)
    {
        Routines.FreeDraws++;
        if (choices.Count > 1) Routines.Multiple++;
        memory.RememberDecision(now, id, source, temperature, sample, choices, reason, eventId, BeginCommitment(now), priority, eligibility);
    }

    /// <summary>Record the failed attempt without starting a goal or consuming a selection draw.</summary>
    internal void Wait(double now, long id, string reason, EligibilityTrace eligibility)
    {
        Routines.Waits++;
        History.Add(new(id, residentId, now, DecisionType.EligibilityWait, "wait", null, null,
            new("No activity passed", reason), InterruptedDecisionId: BeginCommitment(now),
            Outcome: DecisionOutcome.Completed, OutcomeTime: now, OutcomeReason: reason)
            { Priority = DecisionPriority.Flexible, HasEligibility = true, Eligibility = eligibility });
    }

    /// <summary>Starts a rule-based decision and links it to any plan displaced at this instant.</summary>
    /// <param name="now">Current elapsed simulation time in seconds.</param>
    /// <param name="id">Town-wide ID assigned to this decision.</param>
    /// <param name="type">Rule or interaction that initiated the commitment.</param>
    /// <param name="activity">Activity key for the new commitment.</param>
    /// <param name="destinationId">Destination key, if the plan has a site.</param>
    /// <param name="destination">Display name of the destination, if known.</param>
    /// <param name="trigger">Reason and eligibility evidence for the decision.</param>
    /// <param name="priority">Protection against later interruptions, determined at acceptance.</param>
    /// <param name="owner">Physical controller owning the assignment, if any.</param>
    /// <param name="social">Paired invitation evidence for a conversation, if applicable.</param>
    internal void Begin(double now, long id, DecisionType type, string activity, string? destinationId,
        string? destination, DecisionTrigger trigger, DecisionPriority priority,
        object? owner = null, SocialDecisionEvidence? social = null)
    {
        var predecessor = BeginCommitment(now);
        if (social is null) Routines.Rules++;
        else Routines.Social++;
        DutyOwner = owner;
        History.Add(new(id, residentId, now, type, activity, destinationId, destination, trigger,
            SocialEvidence: social, InterruptedDecisionId: predecessor) { IsDuty = owner is not null, Priority = priority });
    }

    /// <summary>
    /// Closes the pending decision in its original history and retains a replacement link for unfinished
    /// work.
    /// </summary>
    /// <param name="now">Current elapsed simulation time in seconds.</param>
    /// <param name="outcome">Final status of the commitment.</param>
    /// <param name="reason">Explanation retained with the outcome.</param>
    internal void End(double now, DecisionOutcome outcome, string reason)
    {
        var id = History.Pending?.DecisionId ?? memory.ActiveDecisionId;
        if (id is null) return;
        displacedId = outcome == DecisionOutcome.Completed ? null : id;
        displacedAt = now;
        DutyOwner = null;
        Reconsidered = false;
        if (History.Pending is not null) History.Close(now, outcome, reason);
        else memory.EndDecision(now, outcome, reason);
    }

    /// <summary>
    /// Rebuilds the decision histories and closes duties, conversations and unavailable goals that cannot
    /// resume after loading.
    /// </summary>
    /// <param name="now">Current elapsed simulation time in seconds.</param>
    /// <param name="saved">Validated decision history and retained sample for this resident.</param>
    /// <param name="goalId">Restored destination key, or <see langword="null"/> when no goal survived.</param>
    internal void Restore(double now, ResidentMemory saved, string? goalId)
    {
        displacedId = null;
        DutyOwner = null;
        Reconsidered = false;
        memory.RestoreDecision(now, goalId, saved.RetainedDecision);
        History.Load(saved.Decisions);
        if (History.Pending is not { } pending) return;
        if (pending.SocialEvidence is not null)
            History.Close(now, DecisionOutcome.Interrupted, "The conversation ended when the town was reloaded.");
        else if (pending.IsDuty)
            History.Close(now, DecisionOutcome.Interrupted, "The town rebuilds physical assignments after reload.");
        else if (pending.DestinationId != goalId)
            History.Close(now, DecisionOutcome.Abandoned, "The saved destination is no longer available.");
    }
}
