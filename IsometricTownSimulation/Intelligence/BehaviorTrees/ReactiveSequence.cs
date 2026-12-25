namespace IsometricTownSimulation.Intelligence.BehaviorTrees;

/// <summary>
/// Rechecks children from the beginning on every tick, stopping at the first
/// failure or running child. The sequence succeeds if every child succeeds.
/// </summary>
internal sealed class ReactiveSequence<T>(string name, params BehaviorNode<T>[] children) : BehaviorNode<T>(name)
{
    /// <summary>Rechecks prerequisites from the first child before advancing through the sequence.</summary>
    /// <param name="context">State passed to each child in order.</param>
    /// <returns>The first failure or running status, or success when all children succeed.</returns>
    public override BehaviorStatus Tick(T context)
    {
        foreach (var child in children)
        {
            var status = child.Tick(context);
            if (status != BehaviorStatus.Success) return status;
        }
        return BehaviorStatus.Success;
    }
}
