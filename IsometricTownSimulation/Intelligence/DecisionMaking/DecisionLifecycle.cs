using IsometricTownSimulation.Intelligence.Memory;

namespace IsometricTownSimulation.Intelligence.DecisionMaking;

/// <summary>
/// Coordinates one resident's commitments. Physical controllers identify a duty by its
/// owner across intent refreshes. Sampled choices keep their original memory evidence.
/// </summary>
internal sealed class DecisionLifecycle(int residentId, MemoryRetention memory)
{
    internal DecisionHistory History { get; } = new();
    internal DecisionPriority Priority => History.Pending?.Priority ?? memory.ActivePriority ?? DecisionPriority.Flexible;
    internal object? DutyOwner { get; private set; }
    internal bool Reconsidered { get; set; }
    private long? displacedId;
    private double displacedAt;

    // A handoff can release one duty and install its replacement in two calls.
    // Only decisions displaced during this update can be the predecessor.
    private long? BeginCommitment(double now)
    {
        // A new commitment always supersedes a pending one, regardless of its source.
        End(now, DecisionOutcome.Interrupted, "Another activity took priority.");
        var id = now == displacedAt ? displacedId : null;
        displacedId = null;
        Reconsidered = false;
        return id;
    }

    internal void BeginSample(double now, long id, DecisionSource source, double temperature,
        SampledChoice sample, List<ChoiceEstimate> choices, string reason, string? eventId, DecisionPriority priority) =>
        memory.RememberDecision(now, id, source, temperature, sample, choices, reason, eventId, BeginCommitment(now), priority);

    internal void Begin(double now, long id, DecisionType type, string activity, string? destinationId,
        string? destination, DecisionTrigger trigger, DecisionPriority priority,
        object? owner = null, SocialDecisionEvidence? social = null)
    {
        var predecessor = BeginCommitment(now);
        DutyOwner = owner;
        History.Add(new(id, residentId, now, type, activity, destinationId, destination, trigger,
            SocialEvidence: social, InterruptedDecisionId: predecessor) { IsDuty = owner is not null, Priority = priority });
    }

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
