namespace IsometricTownSimulation.Intelligence;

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
