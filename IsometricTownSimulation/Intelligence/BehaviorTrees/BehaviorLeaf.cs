namespace IsometricTownSimulation.Intelligence.BehaviorTrees;

/// <summary>
/// Runs a single condition or action and returns its status to the parent node.
/// </summary>
internal sealed class BehaviorLeaf<T>(string name, Func<T, BehaviorStatus> tick) : BehaviorNode<T>(name)
{
    public override BehaviorStatus Tick(T context) => tick(context);
}
