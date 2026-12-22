namespace IsometricTownSimulation.Intelligence.BehaviorTrees;

/// <summary>
/// Tries children in priority order on every tick, stopping at the first running
/// or successful child. The selector fails if every child fails.
/// </summary>
internal sealed class ReactiveSelector<T>(string name, params BehaviorNode<T>[] children) : BehaviorNode<T>(name)
{
    public override BehaviorStatus Tick(T context)
    {
        foreach (var child in children)
        {
            var status = child.Tick(context);
            if (status != BehaviorStatus.Failure) return status;
        }
        return BehaviorStatus.Failure;
    }
}
