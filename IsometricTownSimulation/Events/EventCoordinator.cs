using IsometricTownSimulation.Activities;
using IsometricTownSimulation.Events.Random;
using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Housing;
using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Residents;

namespace IsometricTownSimulation.Events;

/// <summary>
/// Owns the town's random incidents and coordinates apartment fire calls and evacuation duties.
/// </summary>
internal sealed class EventCoordinator(TownSimulation town, int seed)
{
    internal Fight Fight { get; } = new(town);
    internal Arrest Arrest { get; } = new(town);
    internal Breakdowns Breakdowns { get; } = new(town);
    internal Gatherings Gatherings { get; } = new(town);
    internal Incidents Incidents { get; } = new(town, seed);

    /// <summary>
    /// Starts a fire at the selected apartment building, even when it is vacant.
    /// Returns false for an unknown building, a town without resident intelligence,
    /// or a fire crew that has not yet returned from another call.
    /// </summary>
    internal bool StartApartmentFire(string buildingId) =>
        town.Intelligence != null && Incidents.Fire.TryStart(buildingId);

    internal bool IsInspecting(int id) => Breakdowns.IsInspecting(id);

    /// <summary>
    /// Prepares a resident for evacuation by ending their stay, marking any active duty
    /// as interrupted, and resetting their journey, visit, and workstation state.
    /// </summary>
    internal void BeginEvacuation(Resident n)
    {
        town.Homes.EndStay(town.Brain, n.Id);
        if (town.Schedule.Duties.TryGetValue(n.Id, out var appointment) && town.Schedule.RemoveDuty(n.Id))
            town.Brain.ReleaseDuty(n.Id, appointment, DecisionOutcome.Interrupted, "A fire alarm required evacuation.");
        Homes.ResetJourney(n);
        n.VisitStage = "";
        n.AtWorkstation = false;
    }

    /// <summary>
    /// Schedules the resident's evacuation to their assigned assembly point
    /// as an emergency override.
    /// </summary>
    internal Appointment BookEvacuation(Resident n, string site, Point spot, DecisionTrigger trigger) =>
        town.Schedule.Book(n, "evacuation", site, spot, DecisionType.EmergencyOverride, trigger)!;

    /// <summary>
    /// Ends the resident's active evacuation duty and records it as completed
    /// if firefighters gave the all clear, or interrupted otherwise.
    /// </summary>
    internal void ReleaseEvacuation(int id, ApartmentFire scene)
    {
        if (town.Schedule.Duties.GetValueOrDefault(id) is not { Kind: "evacuation" } appointment) return;
        town.Schedule.RemoveDuty(id);
        town.Brain.ReleaseDuty(id, appointment, scene.ClearAt >= 0 ? DecisionOutcome.Completed : DecisionOutcome.Interrupted,
            scene.ClearAt >= 0 ? "Firefighters gave the all clear." : "The evacuation was cut short.");
    }
}
