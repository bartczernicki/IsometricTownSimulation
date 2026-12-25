namespace IsometricTownSimulation.Intelligence.BehaviorTrees;

/// <summary>
/// Runs a single condition or action and returns its status to the parent node.
/// </summary>
internal sealed class BehaviorLeaf<T>(string name, Func<T, BehaviorStatus> tick) : BehaviorNode<T>(name)
{
    /// <summary>Runs this leaf’s condition or action for the current decision cycle.</summary>
    /// <param name="context">State passed to the leaf’s callback.</param>
    /// <returns>The status reported by the callback to its parent node.</returns>
    public override BehaviorStatus Tick(T context) => tick(context);
}
