namespace IsometricTownSimulation.Events.Scheduled;

/// <summary>
/// Creates one set of scheduled event handlers per town so that planning and movement share the same participants.
/// </summary>
internal sealed class ScheduledEvents(TownSimulation town, int seed)
{
    internal Recess Recess { get; } = new(town);
    internal School School { get; } = new(town);
    internal Band Band { get; } = new(town);
    internal BijouTheater Bijou { get; } = new(town);
    internal ShopHours ShopHours { get; } = new(town);
    internal VictoryGarden VictoryGarden { get; } = new(town);
    internal Meals Meals { get; } = new(town);
    internal Mail Mail { get; } = new(town);
    internal Deliveries Deliveries { get; } = new(town, seed);

    internal bool IsDining(int id) => Meals.IsDining(id);
}
