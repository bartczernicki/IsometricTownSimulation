namespace IsometricTownSimulation.Intelligence.BehaviorTrees;

/// <summary>
/// Rechecks children from the beginning on every tick, stopping at the first
/// failure or running child. The sequence succeeds if every child succeeds.
/// </summary>
internal sealed class ReactiveSequence<T>(string name, params BehaviorNode<T>[] children) : BehaviorNode<T>(name)
{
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
