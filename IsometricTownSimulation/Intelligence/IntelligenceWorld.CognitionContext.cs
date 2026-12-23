using IsometricTownSimulation.Intelligence.Perception;

namespace IsometricTownSimulation.Intelligence;

public sealed partial class IntelligenceWorld
{
    // ProtectGoal may release the old goal before the selector reaches the sampling branch.
    private readonly record struct CognitionContext(Mind Mind, AgentSample Observation, bool HadGoal);
}
