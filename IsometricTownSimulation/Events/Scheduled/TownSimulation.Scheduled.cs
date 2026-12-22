using IsometricTownSimulation.Activities;
using IsometricTownSimulation.Events.Scheduled;
using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Housing;

namespace IsometricTownSimulation;

public sealed partial class TownSimulation
{
    internal SaturdayProgram Program { get; }
    internal Recess Recess { get; }
    private readonly School school;
    private readonly Band band;
    private readonly BijouTheater bijou;
    private readonly ShopHours shopHours;
    private readonly VictoryGarden victoryGarden;
    private readonly Meals meals;
    private readonly Mail mail;
    private readonly Deliveries deliveries;

    internal bool DayCycle => dayCycle;
    internal bool Paused => paused;
    internal bool OpeningMorning => openingMorning;
    internal IReadOnlyDictionary<int, Appointment> Duties => duties;

    internal int HomeDoor(int id) => homes[id].Door;
    internal bool IsAway(int id) => homes[id].Phase == HomePhase.Away;
    internal int[] FindWalkPath(int start, int goal) => FindPath(walks, start, goal);
    internal int EntranceNode(Point point) => walks.Single(w => w.Entrance && w.Position == point).Id;
    internal double RoadRow(int index) => RoadZ[index];
    internal Point Mailbox(int house) => walks[mailboxNodes[house]].Position;

    internal (Point Position, Point Outward) NearestEntrance(Point entry)
    {
        var door = walks.Where(w => w.Entrance).MinBy(w => w.Position.Distance(entry))!;
        return (door.Position, door.Outward);
    }
}
