namespace IsometricTownSimulation.Intelligence;

internal sealed class BehaviorLeaf<T>(string name, Func<T, BehaviorStatus> tick) : BehaviorNode<T>(name)
{
    public override BehaviorStatus Tick(T context) => tick(context);
}
