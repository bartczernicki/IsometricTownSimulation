namespace IsometricTownSimulation.Intelligence.DecisionMaking;

/// <summary>Tracks a resident's commitment from the original decision to its final outcome.</summary>
public enum DecisionOutcome
{
    /// <summary>The selected plan is still active.</summary>
    Pending,
    /// <summary>The resident finished the activity or fulfilled the assignment.</summary>
    Completed,
    /// <summary>Another commitment or an external intervention took priority.</summary>
    Interrupted,
    /// <summary>The goal failed, became unavailable or was given up during replanning.</summary>
    Abandoned
}
