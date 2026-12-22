using IsometricTownSimulation.Activities;
using IsometricTownSimulation.Geometry;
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

    internal void Plan(double h, bool wet)
    {
        if (town.Program.Enter("garden", !wet && h >= 9.5 - town.Schedule.TravelLead(32) && h < 11 &&
            !town.Program.IsResolved("garden")))
        {
            town.Schedule.Book(town.Schedule.NearbyResident(CabbageRow), "garden", "allotment", CabbageRow, -Math.PI / 2);
            town.Schedule.Book(town.Schedule.NearbyResident(TomatoRow), "garden", "allotment", TomatoRow, Math.PI / 2, 1);
        }
    }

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
