using IsometricTownSimulation.Intelligence.Motivation;

namespace IsometricTownSimulation.Intelligence.DecisionMaking;

/// <summary>Sets a plan's priority at acceptance and decides which competing offers can displace it.</summary>
internal static class CommitmentPolicy
{
    internal const double Hungry = .68;
    internal const double Tired = .70;
    internal const double Urgent = .90;

    internal static bool ProvidesFood(string activity, string? site) => activity == "eat" || site == "cafe";

    /// <summary>
    /// Sets priority when the resident accepts a decision. Emergency overrides
    /// are critical. Hunger and fatigue can make an otherwise flexible meal
    /// or rest important enough to protect from routine interruptions.
    /// </summary>
    /// <param name="type">Mechanism that started the decision.</param>
    /// <param name="activity">Activity being accepted.</param>
    /// <param name="site">Optional site key identifying amenities such as food at the cafe.</param>
    /// <param name="needs">Hunger and fatigue at the time of acceptance.</param>
    /// <returns>Priority retained for the lifetime of this commitment.</returns>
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

    /// <summary>
    /// Allows an ordinary offer to replace a flexible commitment once its minimum
    /// time has elapsed. A deadline can displace any noncritical commitment.
    /// Evacuation and other safety interventions are handled directly by their controllers.
    /// </summary>
    /// <param name="priority">Priority assigned to the current plan.</param>
    /// <param name="minimumElapsed">Whether the minimum commitment time has passed.</param>
    /// <param name="deadline">Whether the competing offer has a deadline.</param>
    /// <returns>True if the offer can displace the current plan.</returns>
    internal static bool CanYield(DecisionPriority priority, bool minimumElapsed, bool deadline = false) =>
        deadline ? priority != DecisionPriority.Critical : priority == DecisionPriority.Flexible && minimumElapsed;

    /// <summary>
    /// Always protects a critical goal from routine replanning. Important goals
    /// and reserved activities retain this protection while the trip progresses.
    /// </summary>
    /// <param name="priority">Priority of the active goal.</param>
    /// <param name="reserved">Whether the resident holds a physical activity slot.</param>
    /// <param name="progressing">Whether recent observations show continued progress.</param>
    /// <returns>True if the active goal should skip routine utility comparison.</returns>
    internal static bool ProtectsProgress(DecisionPriority priority, bool reserved, bool progressing) =>
        priority == DecisionPriority.Critical || (priority == DecisionPriority.Important || reserved) && progressing;

    internal static bool IsFriend(Relationship? contact) =>
        contact is { Conversations: >= 2, Trust: >= .25, Affinity: >= .20 };
}
