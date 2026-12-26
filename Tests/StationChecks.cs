namespace IsometricTownSimulation.Intelligence;

public sealed partial class IntelligenceWorld
{
    /// <summary>
    /// Samples complete new choice lists and counts train stops with actual platform or bench users.
    /// This partial is compiled only into TownChecks and never makes decisions for residents.
    /// </summary>
    internal static void CheckStationAttendance()
    {
        int sets = 0, opportunities = 0, selections = 0, arrivals = 0, attended = 0, platformVisits = 0;
        foreach (var seed in new[] { 1946, 2046 })
        {
            var town = new TownSimulation(seed, true);
            town.Configure("people", 300);
            town.Configure("traffic", 80);
            town.Configure("time", 14);
            town.Configure("randomness", .5);
            var world = town.Brain;
            var previous = world.minds.Select(m => m.Choices).ToArray();
            var platform = world.byAffordance["platform"];
            var benches = world.byAffordance["station-wait"];
            var stopped = false;
            var visited = false;
            var waiting = false;
            while (town.Elapsed < 1200)
            {
                town.Advance(TownSimulation.FixedStep);
                // Count actual choices, not routine reconsiderations. The fresh list holds
                // all alternatives, even those omitted from the 12 entries in saved history.
                foreach (var mind in world.minds)
                {
                    var id = mind.Identity.Id;
                    if (ReferenceEquals(previous[id], mind.Choices)) continue;
                    previous[id] = mind.Choices;
                    if (mind.Memory.Count == 0 || mind.Memory.EpisodeAt(mind.Memory.Count - 1) is not { Decision: { } decision } entry ||
                        entry.At != world.now) continue;
                    sets++;
                    if (mind.Choices.Exists(c => c.AffordanceId == "platform")) opportunities++;
                    if (decision.SelectedAffordanceId == "platform") selections++;
                }
                if (world.AtPlatform)
                {
                    // Occupancy requires observed arrival and performance. Reservations alone
                    // also include residents still travelling from elsewhere in town.
                    visited |= platform.Occupancy > 0;
                    waiting |= benches.Occupancy > 0;
                }
                else if (stopped)
                {
                    arrivals++;
                    if (visited) platformVisits++;
                    if (visited || waiting) attended++;
                    visited = waiting = false;
                }
                stopped = world.AtPlatform;
            }
        }
        Console.WriteLine($"Platform in {opportunities}/{sets} decision sets ({(double)opportunities / sets:P2}), selected {selections} times. " +
            $"Stops with platform visits {platformVisits}/{arrivals}, platform or bench visits {attended}/{arrivals}.");
        // Measured before the station changes using the same seeds, input settings and sampler.
        const double baselineShare = 153d / 10804;
        if (sets == 0 || (double)opportunities / sets < 2 * baselineShare)
            throw new InvalidOperationException("Platform opportunities did not double relative to the baseline");
        if (arrivals != 20 || platformVisits == 0)
            throw new InvalidOperationException("Expected actual platform visitors across the twenty scheduled stops");
    }
}
