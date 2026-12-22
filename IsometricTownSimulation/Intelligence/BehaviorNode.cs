namespace IsometricTownSimulation.Intelligence;

internal abstract class BehaviorNode<T>(string name)
{
    public string Name { get; } = name;
    public abstract BehaviorStatus Tick(T context);
}
