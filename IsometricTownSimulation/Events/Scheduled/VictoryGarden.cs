using IsometricTownSimulation.Activities;
using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Residents;

namespace IsometricTownSimulation.Events.Scheduled;

/// <summary>
/// Brings two residents to the Maple Court garden in the morning to water
/// cabbages and harvest tomatoes for the diner. Rain cancels the visit.
/// </summary>
internal sealed class VictoryGarden(TownSimulation town)
{
    internal static readonly Point CabbageRow = new(-33.46, 80.45), TomatoRow = new(-33.04, 82.7);
    internal static Point Center => (TomatoRow + CabbageRow) * .5;

    /// <summary>
    /// Invites a nearby resident for each vegetable row when the dry-weather gardening window opens.
    /// </summary>
    /// <param name="h">The current town time in fractional hours on the 24-hour clock.</param>
    /// <param name="wet">Whether rain prevents garden work.</param>
    internal void Plan(double h, bool wet)
    {
        if (wet || h < 9.5 - town.Schedule.TravelLead(32) || h >= 11 || town.Program.IsResolved("garden")) return;

        // After a clock jump all nearby adults can still be leaving home.
        // Retry an unfilled row on the next schedule pass without replacing its partner.
        for (var row = 0; row < 2; row++)
        {
            if (town.Schedule.Duties.Values.Any(d => d.Kind == "garden" && d.Slot == row)) continue;
            var mark = row == 0 ? CabbageRow : TomatoRow;
            Resident? neighbor;
            do
            {
                neighbor = town.Schedule.NearbyResident(mark, invitation: RoutineKind.Garden);
                if (neighbor == null || neighbor.Position.Distance(mark) > 48) return;
            } while (!town.Brain.AcceptGarden(neighbor.Id));
            town.Schedule.Book(neighbor, "garden", "allotment", mark, DecisionType.AssignedActivity,
                new("Garden work", "Help tend a row of vegetables.", 9.5, 11,
                    Eligibility: "Nearby adult available in dry weather"), row == 0 ? -Math.PI / 2 : Math.PI / 2, row);
        }
    }

    /// <summary>
    /// Guides a gardener to the assigned row and times the watering or harvesting gesture.
    /// </summary>
    /// <param name="d">The row assignment and current animation state.</param>
    /// <param name="n">The gardener following the assignment.</param>
    /// <param name="h">The current town time in fractional hours on the 24-hour clock.</param>
    /// <param name="wet">Whether rain ends the visit.</param>
    /// <param name="at">Whether the resident has reached the current target.</param>
    /// <param name="age">Simulation seconds since reaching the current target, or zero before arrival.</param>
    /// <returns><see langword="true"/> while the gardening appointment can continue.</returns>
    internal bool Direct(Appointment d, Resident n, double h, bool wet, bool at, double age)
    {
        if (wet || h < 9.5 - town.Schedule.TravelLead(32) || h >= 11) return false;
        var title = !at ? "Walking to the victory plots at Maple Court." :
            d.Slot == 0 ? "Watering cabbages in the victory garden." : "Picking ripe tomatoes for the diner.";
        if (at && h >= 9.5)
        {
            d.Pose = d.Slot == 0 ? "watering" : "harvest";
            d.Progress = age % 8 / 8;
        }
        return town.Schedule.DirectToMark(d, n, title, at);
    }
}
