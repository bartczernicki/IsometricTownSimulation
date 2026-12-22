using IsometricTownSimulation.Events.Random;
using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Residents;
using IsometricTownSimulation.Transportation.Vehicles;

namespace IsometricTownSimulation;

public sealed partial class TownSimulation
{
    private readonly Fight fight;
    private readonly Arrest arrest;
    private readonly Breakdowns breakdowns;
    private readonly Gatherings gatherings;
    private readonly Incidents incidents;

    /// <summary>
    /// Starts a fire at the selected apartment building, even when it is vacant.
    /// Returns false for an unknown building, a town without resident intelligence,
    /// or a fire crew that has not yet returned from another call.
    /// </summary>
    public bool StartApartmentFire(string buildingId) =>
        intelligence != null && incidents.Fire.TryStart(buildingId);

    // Events use the town's current clock and active ranges, including after a
    // population change. The underlying collections remain owned by the town.
    internal double Elapsed => elapsed;
    internal double EventFrequency => cognitiveEvents;
    internal int Population => population;
    internal int Traffic => traffic;
    internal IntelligenceWorld Brain => intelligence ??
        throw new InvalidOperationException("Resident intelligence is disabled for this town.");
    internal IEnumerable<Resident> ActiveResidents => neighbors.Take(population);
    internal Resident Resident(int id) => neighbors[id];
    internal Car Vehicle(int id) => cars[id];
    internal bool IsInspecting(int id) => breakdowns.IsInspecting(id);
    internal bool HasDuty(int id) => duties.ContainsKey(id);
    internal void RemoveDuty(int id) => duties.Remove(id);
    internal bool IsDining(int id) => meals.IsDining(id);

    internal Point StreetPosition(int node) => streets[node].Position;
    internal Point WalkPosition(int node) => walks[node].Position;
    internal bool NearJunction(Point position) => streets.Any(s => s.Position.Distance(position) < 7);
    internal int HomeBuilding(int id) => homes[id].Building;
    internal bool AtHomeDoor(Resident n) => n.Node == homes[n.Id].Door;
    internal void BeginEvacuation(Resident n)
    {
        EndStay(Brain, n.Id);
        if (duties.Remove(n.Id)) Brain.ReleaseDuty(n.Id);
        ResetJourney(n);
        n.VisitStage = "";
        n.AtWorkstation = false;
    }

    internal void BookEvacuation(Resident n, string site, Point spot) => Book(n, "evacuation", site, spot);
    internal void ReleaseEvacuation(int id)
    {
        if (duties.GetValueOrDefault(id)?.Kind == "evacuation") duties.Remove(id);
        Brain.ReleaseDuty(id);
    }

    internal void RequestScheduleRefresh() => dayChanged = true;
}
