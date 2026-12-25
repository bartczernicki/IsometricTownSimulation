namespace IsometricTownSimulation.Intelligence.BehaviorTrees;

/// <summary>
/// Defines a named step in a behavior tree. Each tick evaluates the current context
/// and reports whether the step failed, is running or succeeded.
/// </summary>
internal abstract class BehaviorNode<T>(string name)
{
    public string Name { get; } = name;

    /// <summary>Evaluates this node for one decision cycle.</summary>
    /// <param name="context">State shared by the nodes participating in this cycle.</param>
    /// <returns>The node's current success, failure or running status.</returns>
    public abstract BehaviorStatus Tick(T context);
}
