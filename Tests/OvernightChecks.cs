using IsometricTownSimulation;
using IsometricTownSimulation.Events.Scheduled;

internal static class OvernightChecks
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    public static void Run(int seed, bool incidents = false)
    {
        var town = new TownSimulation(seed, true);
        town.Configure("people", 300);
        town.Configure("traffic", 80);
        town.Configure("speed", 4);
        town.Configure("dayCycle", true);
        town.Configure("eventFrequency", incidents ? 1 : 0);
        var prev = town.Advance(0);
        var groups = new HashSet<string>();
        var balconies = new HashSet<int>();
        var homeBeforeBed = new HashSet<int>();
        var asleep = new HashSet<int>();
        var children = new HashSet<int>();
        var morning = new HashSet<int>();
        var outsiders = 0;
        var jumps = 0;
        var totalTeenTrips = 0;
        var steps = 0;
        var earlyHour = 0;
        for (var step = 0; step < 25.5 / TownSimulation.TownHoursPerSecond; step++)
        {
            var s = town.Advance(.25);
            foreach (var m in s.Moments!) groups.Add(m.Kind);
            int feet = 0, young = 0;
            foreach (var n in s.Neighbors)
            {
                if (!n.Active) continue;
                var past = prev.Neighbors[n.Id];
                var room = s.Apartments![n.Id];
                var child = n.Appearance!.Category == "child";
                if (room.Lit && s.Time is >= 17 and < 24) homeBeforeBed.Add(n.Id);
                if (room.Sleeping && homeBeforeBed.Contains(n.Id)) asleep.Add(n.Id);
                if (room.Lit && s.Time is >= 4 and < 9 && asleep.Contains(n.Id)) morning.Add(n.Id);
                if (n.Interaction?.Kind == "balcony") balconies.Add(n.Id);
                if (child && n.VehicleId.HasValue) totalTeenTrips++;
                if (child && n.Activity == "assist") throw new InvalidOperationException($"Child {n.Id} attending an emergency.");
                if (past.VehicleId is null && n.VehicleId is null && past.Revision == n.Revision)
                {
                    var delta = Math.Sqrt(Math.Pow(n.X - past.X, 2) + Math.Pow(n.Z - past.Z, 2));
                    // A late musician may dash for the bandstand in the last
                    // half hour. Each sample spans one simulation second at 4×.
                    var limit = past.Activity == "band" && n.Activity == "band" && prev.Time is >= 15.5 and < 16
                        ? Band.MaxConcertPace : 3.5;
                    if (delta > limit + 1e-8 && jumps++ < 5)
                        Console.WriteLine($"JUMP seed={seed} t={step} #{n.Id} {past.Activity}/{past.State} {past.X:F2},{past.Z:F2} → {n.Activity}/{n.State} {n.X:F2},{n.Z:F2}.");
                }
                if (n.Inside) continue;
                feet++;
                if (child)
                {
                    young++;
                    if (s.Time is >= 1 and < 4)
                        if (children.Add(n.Id)) Console.WriteLine($"Late child {n.Id} {n.X:F1},{n.Z:F1} {n.Activity}/{n.State}.");
                }
            }
            if (s.Time < .05) outsiders = feet;
            if (s.Time is >= 2.95 and < 3.05) earlyHour = feet;
            if (s.Time % 1 == 0 && (s.Time > 17 || s.Time < 8))
                Console.WriteLine($"{s.Time:F0}h {feet} outside ({young} children), {s.Apartments!.Count(a => a.Lit)} lit, {s.Apartments!.Count(a => a.Sleeping)} asleep.");
            prev = s;
            steps++;
        }
        Console.WriteLine($"Seed {seed} over {steps} steps. {outsiders} at midnight, {earlyHour} at three. {children.Count} late children [{string.Join(',',children)}], {totalTeenTrips} child driver steps. {jumps} jumps. {balconies.Count} used balconies, {asleep.Count} lights went off at bed, {morning.Count} turned on at dawn.");
        Console.WriteLine("Observed " + string.Join(", ", groups));
        Check(totalTeenTrips == 0, "Child driving.");
        Check(asleep.Count > 100 && morning.Count > 90, "The same residents need a coherent overnight routine.");
        Check(outsiders < 140 && earlyHour < 50, "The moving clock did not quiet the streets.");
        Check(children.Count == 0, "Children still outdoors after 1 AM.");
        Check(jumps == 0, "Teleporting on foot.");
        var expected = new[] { "nightowl", "strays", "edition", "bijou" };
        Check(expected.All(groups.Contains) && (incidents || groups.Contains("garden") && groups.Contains("balcony")),
            "Missing moving-clock scene.");
    }
}
