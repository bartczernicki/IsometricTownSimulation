using IsometricTownSimulation.Intelligence.Motivation;

namespace IsometricTownSimulation.Intelligence.DecisionMaking;

/// <summary>Sets a plan's priority at acceptance and decides which competing offers can displace it.</summary>
internal static class CommitmentPolicy
{
    internal const double Hungry = .68;
    internal const double Tired = .70;
    internal const double Urgent = .90;

    internal static bool ProvidesFood(string activity, string? site) => activity == "eat" || site == "cafe";

    internal static DecisionPriority Classify(DecisionType type, string activity, string? site, in NeedState needs)
    {
        if (type == DecisionType.EmergencyOverride) return DecisionPriority.Critical;
        if (type is DecisionType.ScheduledObligation or DecisionType.AssignedActivity or DecisionType.SocialDecision ||
            activity is "work" or "deliver" or "assist" or "evening" or "nightwalk" or "recovery" ||
            ProvidesFood(activity, site) && needs.Hunger >= Hungry ||
            activity == "rest" && needs.Fatigue >= Tired)
            return DecisionPriority.Important;
        return DecisionPriority.Flexible;
    }

    // Deadlines can replace an ordinary commitment. Safety interventions such as
    // evacuation are handled directly by their physical controllers.
    internal static bool CanYield(DecisionPriority priority, bool minimumElapsed, bool deadline = false) =>
        deadline ? priority != DecisionPriority.Critical : priority == DecisionPriority.Flexible && minimumElapsed;

    internal static bool ProtectsProgress(DecisionPriority priority, bool reserved, bool progressing) =>
        priority == DecisionPriority.Critical || (priority == DecisionPriority.Important || reserved) && progressing;

    internal static bool IsFriend(Relationship? contact) =>
        contact is { Conversations: >= 2, Trust: >= .25, Affinity: >= .20 };
}
