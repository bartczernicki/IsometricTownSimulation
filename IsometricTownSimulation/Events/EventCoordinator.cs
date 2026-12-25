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
    /// </summary>
    /// <param name="buildingId">The apartment court ID from the town layout.</param>
    /// <returns>
    /// <see langword="true"/> if the alarm started a new response, or <see langword="false"/>
    /// if the court is unknown, resident intelligence is unavailable or the crew is still on a call.
    /// </returns>
    internal bool StartApartmentFire(string buildingId) =>
        town.Intelligence != null && Incidents.Fire.TryStart(buildingId);

    internal bool IsInspecting(int id) => Breakdowns.IsInspecting(id);

    /// <summary>
    /// Prepares a resident for evacuation by ending their stay, marking any active duty
    /// as interrupted, and resetting their journey, visit, and workstation state.
    /// </summary>
    /// <param name="n">The tenant whose normal routine the alarm interrupts.</param>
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
    /// <param name="n">The tenant leaving the building.</param>
    /// <param name="site">The affected apartment court ID.</param>
    /// <param name="spot">The sidewalk position assigned to this tenant.</param>
    /// <param name="trigger">The alarm and eligibility details recorded in the decision history.</param>
    /// <returns>The emergency appointment that will carry the evacuation instructions.</returns>
    internal Appointment BookEvacuation(Resident n, string site, Point spot, DecisionTrigger trigger) =>
        town.Schedule.Book(n, "evacuation", site, spot, DecisionType.EmergencyOverride, trigger)!;

    /// <summary>
    /// Ends the resident's active evacuation duty and records it as completed
    /// if firefighters gave the all clear, or interrupted otherwise.
    /// </summary>
    /// <param name="id">The resident ID whose evacuation duty should end.</param>
    /// <param name="scene">The fire response whose all-clear time determines the outcome.</param>
    internal void ReleaseEvacuation(int id, ApartmentFire scene)
    {
        if (town.Schedule.Duties.GetValueOrDefault(id) is not { Kind: "evacuation" } appointment) return;
        town.Schedule.RemoveDuty(id);
        town.Brain.ReleaseDuty(id, appointment, scene.ClearAt >= 0 ? DecisionOutcome.Completed : DecisionOutcome.Interrupted,
            scene.ClearAt >= 0 ? "Firefighters gave the all clear." : "The evacuation was cut short.");
    }
}
