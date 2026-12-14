using Americana.Simulation;

internal static class SaturdayChecks
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    public static void Run()
    {
        var town = new TownSimulation(1946, true);
        town.Configure("eventFrequency", 0);
        town.Configure("traffic", 0);
        town.Configure("speed", 4);
        var announcements = new Dictionary<string, HashSet<string>>();
        var poses = new HashSet<string>();
        var guests = new HashSet<int>();
        var pupils = new HashSet<int>();
        var staff = new HashSet<string>();
        var actions = new HashSet<string>();
        var visited = false;
        var together = false;
        var shutdown = false;

        TownSimulation.Snapshot Watch(double hour, int seconds)
        {
            town.Configure("time", hour);
            var step = town.Advance(.25);
            if (hour == 12) guests.Clear();
            poses.Clear();
            actions.Clear();
            for (int i = 0; i < seconds; i++)
            {
                if (i != 0) step = town.Advance(.25);
                foreach (var n in step.Neighbors.Where(n => n.Active))
                {
                    actions.Add(n.Activity);
                    if (n.Activity == "escort" && n.Walking)
                        together |= step.Neighbors.Any(p => p.Activity == "pupil" && p.Walking &&
                            Math.Abs(n.X - p.X) + Math.Abs(n.Z - p.Z) < 3);
                    if (n.Activity == "pupil" && n.Inside) pupils.Add(n.Id);
                    if (n.Interaction is not { } pose) continue;
                    poses.Add(pose.Kind);
                    if (pose.Kind == "eating" && pose.Id.StartsWith("cafe-")) guests.Add(n.Id);
                    if (pose.Kind is "opening" or "closing") staff.Add(pose.Id);
                }
                foreach (var moment in step.Moments!.Where(m => m.Id.StartsWith("event-day-")))
                {
                    if (!announcements.TryGetValue(moment.Kind, out var ids)) announcements[moment.Kind] = ids = [];
                    ids.Add(moment.Id);
                    Check(ids.Count == 1, $"Repeated announcement for {moment.Kind}");
                    Check(town.GetIncidents().Count(e => e.Id == moment.Id && !e.Resolved) == 1, "Missing bulletin entry");
                    if (moment.Kind == "concert" && !visited)
                    {
                        var visit = town.PauseForMoment(moment.Id);
                        var frozen = town.Advance(.25);
                        Check(visit is { TownEvent: true, Kind: "concert" } && frozen.Paused && frozen.Elapsed == step.Elapsed, "Pause at concert");
                        town.Configure("paused", false);
                        visited = true;
                    }
                }
            }
            Console.WriteLine($"{hour}h · {string.Join(", ", poses)}");
            return step;
        }
        // Let the normal 3:30 PM startup book the class before moving the slider back.
        for (int i = 0; i < 15; i++) town.Advance(.25);
        Watch(7.25, 28);
        Check(announcements.ContainsKey("schoolrun") && actions.Contains("escort"), "School walk missing");
        Watch(8, 165);
        Check(together && pupils.Count >= 3 && poses.Contains("opening"), "Class attendance or shop opening missing");
        Watch(12, 205);
        Check(announcements.ContainsKey("lunch") && guests.Count > 6 && poses.Contains("serving"), "Lunch turnover or service missing");
        town.Configure("weather", "rain");
        Watch(12.25, 18);
        Check(!poses.Contains("serving") && !poses.Contains("clearing"), "Rain on the patio");
        town.Configure("clearWeather", true);
        var end = Watch(16.25, 175);
        Check(announcements.ContainsKey("dismissal") && visited && actions.Contains("home"), "Dismissal and concert");
        Check(new[] { "drum", "trumpet", "trombone", "applause" }.All(k =>
            end.Neighbors.Any(n => n.Interaction?.Kind == k)), "Band stopped while clock held");
        Check(!end.Moments!.Any(m => m.Kind == "dismissal"), "Repeated dismissal");
        town.Configure("paused", true);
        town.Configure("weather", "rain");
        var rainy = town.Advance(0);
        Check(!rainy.Moments!.Any(m => m.Kind == "concert") && !rainy.Neighbors.Any(n => n.Interaction?.Kind == "drum"),
            "Stale concert while paused");
        town.Configure("paused", false);
        Check(!Watch(16.25, 2).Moments!.Any(m => m.Kind == "concert"), "Rain cancellation");
        town.Configure("clearWeather", true);
        Watch(18, 160);
        Check(poses.Contains("closing"), "Evening closing missing");
        var midnight = Watch(0, 10).Moments!;
        Check(midnight.Any(m => m.Kind == "nightowl") && !midnight.Any(m => m.Id.StartsWith("event-day-") &&
            m.Kind is not ("nightowl" or "strays")), "Wrong schedule at midnight");
        town.Configure("time", 11.2);
        town.Configure("dayCycle", true);
        var moving = false;
        for (int i = 0; i < 56; i++)
            moving |= town.Advance(.25).Moments!.Any(m => m.Kind == "lunch");
        Check(moving, "Running clock missed lunch");
        var inClass = new HashSet<int>();
        var sameClass = false;
        var shows = new HashSet<string>();
        var live = new HashSet<string>();
        for (int i = 0; i < 190; i++)
        {
            var step = town.Advance(.25);
            if (step.Time < 16)
                foreach (var child in step.Neighbors.Where(n => n.Activity == "pupil" && n.Inside))
                    inClass.Add(child.Id);
            if (step.Neighbors.Any(n => n.Activity == "leaving" && inClass.Contains(n.Id))) sameClass = true;
            foreach (var m in step.Moments!.Where(m => m.Kind is "concert" or "dismissal"))
            {
                shows.Add(m.Kind);
                live.Add(m.Id);
            }
            shutdown |= step.Time > 17 && !step.Moments!.Any(m => m.Kind == "concert");
        }
        Check(sameClass && shows.Count == 2 && live.Count == 2 && shutdown, $"Moving clock missed dismissal or concert. Observed {string.Join(',', shows)}, {live.Count} occurrences, shutdown {shutdown}");
        Console.WriteLine($"Saturday checks passed with {staff.Count} door visits.");
    }
}
