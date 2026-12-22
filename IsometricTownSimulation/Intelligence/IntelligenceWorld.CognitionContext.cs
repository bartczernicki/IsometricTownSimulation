using IsometricTownSimulation.Intelligence.Perception;

namespace IsometricTownSimulation.Intelligence;

public sealed partial class IntelligenceWorld
{
    private readonly record struct CognitionContext(Mind Mind, AgentSample Observation);
}
