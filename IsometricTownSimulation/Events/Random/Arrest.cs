using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Residents;
using IsometricTownSimulation.Services.Police;

namespace IsometricTownSimulation.Events.Random;

/// <summary>
/// Starts a public drunkenness arrest when the night officer encounters one
/// or two patrons near Ott’s Bar after they have finished three rounds.
/// Reserves their positions and hands the stop to the patrol for booking.
/// </summary>
internal sealed class Arrest(TownSimulation town)
{
    /// <summary>
    /// Starts a closing-time arrest near the bar or adds a second eligible patron to an existing stop.
    /// Removes the detained patrons' scheduled duties and records their positions.
    /// </summary>
    /// <param name="run">The patrol that will approach and detain the patrons.</param>
    /// <param name="places">The station's remaining capacity for this call, including anyone already stopped.</param>
    /// <param name="entrance">The bar entrance used to limit the search area.</param>
    /// <returns><see langword="true"/> if at least one patron was added to the stop.</returns>
    internal bool TryMakeArrest(PoliceRun run, int places, Point entrance)
    {
        var officer = town.Resident(run.Officer);
        var brain = town.Brain;
        if (town.ClockHour is < 2 or >= 2.5 || places <= 0 || officer.Crossing ||
            officer.VisitStage != "" || officer.VehicleId.HasValue || brain.Events.Count(e => !e.Resolved) >= 16) return false;
        Resident? first = null, second = null;
        foreach (var (n, rounds) in town.Police.ClosingPatrons())
        {
            if (rounds != 3) continue;
            if (n.Crossing || n.State == "Waiting to cross" || n.VisitStage != "" || n.VehicleId.HasValue ||
                n.CourtesyPoint != null || town.Courtesy.OnRoad(n.Position) || n.Position.Distance(entrance) > 10 ||
                officer.Position.Distance(n.Position) > 5 || town.WalkDetours.CrossesRoad(officer.Position, n.Position)) continue;
            if (run.Incident != null)
            {
                // The two counter stools can empty a few seconds apart.
                // Accept a second walker only at the same physical stop.
                if (n.Position.Distance(run.OfficerMark) > 2.5) continue;
                town.Schedule.RemoveDuty(n.Id);
                run.People = [run.People[0], n.Id];
                run.Marks = [run.Marks[0], n.Position];
                run.Ready = -1;
                return true;
            }
            if (first == null) first = n;
            else if (first.Position.Distance(n.Position) <= 3) { second = n; break; }
            if (places == 1) break;
        }
        if (first == null) return false;
        var middle = second == null ? first.Position : (first.Position + second.Position) * .5;
        if (town.Police.ArrestMark(middle, new(1, 0)) is not { } mark) return false;
        var names = second == null ? first.Name : $"{first.Name} and {second.Name}";
        run.Incident = brain.NotifyEvent("arrest", $"Public drunkenness at Ott’s Bar · {names}", middle.X, middle.Z, 3600);
        run.People = second == null ? [first.Id] : [first.Id, second.Id];
        run.Marks = second == null ? [first.Position] : [first.Position, second.Position];
        foreach (var id in run.People) town.Schedule.RemoveDuty(id);
        run.OfficerMark = mark;
        run.Begin(PoliceStage.Approach);
        return true;
    }
}
