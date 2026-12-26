namespace IsometricTownSimulation.Intelligence.DecisionMaking;

/// <summary>
/// Identifies the mechanism that selected an activity. ContinuedCommitment describes
/// the current state of a decision and never replaces its original type.
/// </summary>
public enum DecisionType
{
    ProbabilisticChoice,
    ScheduledObligation,
    ReactiveDecision,
    SocialDecision,
    AssignedActivity,
    ContinuedCommitment,
    EmergencyOverride,
    EligibilityWait,
    RoutineChoice
}
