namespace IsometricTownSimulation.Intelligence.DecisionMaking;

/// <summary>Identifies why a resident reached the behavior tree's softmax selection step.</summary>
public enum DecisionSource
{
    /// <summary>The resident had no goal to protect when deliberation began.</summary>
    FreeChoice,
    /// <summary>The resident released an existing goal after reconsidering its utility.</summary>
    Replanning
}
