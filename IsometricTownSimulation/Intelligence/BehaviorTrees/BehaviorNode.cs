namespace IsometricTownSimulation.Intelligence.BehaviorTrees;

/// <summary>
/// Defines a named step in a behavior tree. Each tick evaluates the current context
/// and reports whether the step failed, is running or succeeded.
/// </summary>
internal abstract class BehaviorNode<T>(string name)
{
    public string Name { get; } = name;
    public abstract BehaviorStatus Tick(T context);
}
