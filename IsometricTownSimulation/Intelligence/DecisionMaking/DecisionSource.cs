namespace IsometricTownSimulation.Intelligence.DecisionMaking;

/// <summary>Identifies why a resident sampled a new activity.</summary>
public enum DecisionSource
{
    /// <summary>The resident had no goal to protect when deliberation began.</summary>
    FreeChoice,
    /// <summary>The resident released an existing goal after reconsidering its utility.</summary>
    Replanning,
    /// <summary>A choice within a routine or an invitation that can be declined.</summary>
    Routine
}
