using IsometricTownSimulation;
using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Snapshots;

internal static class SaturdayChecks
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Timetable()
    {
        var scenes = TownSimulation.Saturday;
        string[] kinds =
        [
            "strays", "barclose", "edition", "produce", "provisions", "schoolrun", "garden", "recess",
            "lunch", "studio", "dismissal", "concert", "liquor", "dinner", "bijou", "nightowl"
        ];
        Check(scenes.Select(scene => scene.Kind).SequenceEqual(kinds), "Saturday time picker entries changed");
        foreach (var scene in scenes)
            Check(scene.Includes(scene.Start) && !scene.Includes(scene.End), $"Invalid clock window for {scene.Kind}");
        Check(scenes.Where(scene => scene.Includes(0)).Select(scene => scene.Kind).SequenceEqual(["strays", "nightowl"]),
            "The evening set must continue across midnight when the wash yard opens");
        Check(scenes.Where(scene => scene.Includes(16)).Select(scene => scene.Kind)
            .SequenceEqual(["dismissal", "concert", "liquor"]), "The three 4 PM events must run together");
    }

    private static void ClockRate()
    {
        foreach (var autonomous in new[] { false, true })
        {
            var town = new TownSimulation(1946, autonomous);
            town.Configure("people", 0);
            town.Configure("traffic", 0);
            town.Configure("eventFrequency", 0);
            town.Configure("dayCycle", true);
            foreach (var speed in new[] { .5, 1, 2, 4 })
            {
                town.Configure("time", 23.5);
                town.Configure("speed", speed);
                var before = town.Advance(0);
                for (int i = 0; i < 4; i++) town.Advance(.25);
                var after = town.Advance(0);
                Check(Math.Abs((after.Time - before.Time) * 60 - speed) < 1e-8 &&
                    Math.Abs(after.Elapsed - before.Elapsed - speed) < 1e-8,
                    $"Expected {speed} town minutes and unchanged motion per real second at {speed}×");
            }
            town.Configure("speed", 1);
            town.Configure("time", 23 + 59.0 / 60);
            for (int i = 0; i < 4; i++) town.Advance(.25);
            var midnight = town.Advance(0);
            Check(midnight.Time == 0, "Midnight must occur on the minute boundary");
            town.Configure("paused", true);
            Check(town.Advance(.25).Elapsed == midnight.Elapsed, "Pause advanced the town");
            town.Configure("paused", false);
            town.Configure("dayCycle", false);
            var held = town.Advance(.25);
            Check(held.Time == 0 && held.Elapsed > midnight.Elapsed, "Holding the hour stopped motion");
        }
    }

    public static void Run()
    {
        Timetable();
        SchoolAttendance();
        WalkingGroups();
        ClockRate();
        var town = new TownSimulation(1946, true);
        town.Configure("eventFrequency", 0);
        town.Configure("traffic", 0);
        town.Configure("speed", 4);
        var announcements = new Dictionary<string, HashSet<string>>();
        var poses = new HashSet<string>();
        var guests = new HashSet<int>();
        var pupils = new HashSet<int>();
        var recess = new Dictionary<int, (double First, double Last)>();
        var bandWalk = new HashSet<int>();
        var bandDoors = new HashSet<int>();
        var staff = new HashSet<string>();
        var actions = new HashSet<string>();
        var visited = false;
        var together = false;
        var shutdown = false;

        Snapshot Watch(double hour, int seconds)
        {
            town.Configure("time", hour);
            var step = town.Advance(.25);
            if (hour is 12 or 18) guests.Clear();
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
                    if (n.Activity == "band" && n.State == "Leaving home") bandDoors.Add(n.Id);
                    if (n.Activity == "band" && n.Walking && !n.Inside) bandWalk.Add(n.Id);
                    if (n.Interaction is not { } pose) continue;
                    poses.Add(pose.Kind);
                    if (n.Activity == "recess" && pose.Kind is "catch" or "hopscotch" or "swing" or "sandbox" or "slide" or "skipping")
                    {
                        Check(n.Z > 70 && n.Appearance?.Category == "child", "Only children at the playground can start playing");
                        recess[n.Id] = (recess.TryGetValue(n.Id, out var prior) ? prior.First : step.Elapsed, step.Elapsed);
                    }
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
        // Let the held afternoon book the class before moving the slider back.
        for (int i = 0; i < 15; i++) town.Advance(.25);
        Watch(7.25, 28);
        Check(announcements.ContainsKey("schoolrun") && actions.Contains("escort"), "School walk missing");
        Watch(8, 165);
        Check(together && pupils.Count >= 16 && poses.Contains("opening"), $"Class attendance ({pupils.Count}) or shop opening missing");
        var after = Watch(10, 151);
        Check(announcements.ContainsKey("recess") && recess.Count >= 16, $"Only {recess.Count} pupils made it to recess");
        Check(recess.Values.All(t => Math.Abs(t.Last - t.First + 1 - 1 / TownSimulation.TownHoursPerSecond) <= 1),
            "Recess should include a full town hour of play after arrival");
        foreach (var id in recess.Keys)
        {
            var pupil = after.Neighbors[id];
            Check(pupils.Contains(id) && pupil is { Inside: true, Activity: "pupil" },
                $"Pupil {id} did not return to class after recess ({pupil.State} at {pupil.X:F2}, {pupil.Z:F2}).");
        }
        Check(!after.Moments!.Any(m => m.Kind == "recess"), "Held clock started a second recess");
        Watch(12, 205);
        Check(announcements.ContainsKey("lunch") && guests.Count > 6 && poses.Contains("serving"), "Lunch turnover or service missing");
        town.Configure("weather", "rain");
        Watch(12.25, 18);
        Check(!poses.Contains("serving") && !poses.Contains("clearing"), "Rain on the patio");
        town.Configure("clearWeather", true);
        var end = Watch(16.25, 175);
        Check(announcements.ContainsKey("dismissal") && visited && actions.Contains("home"), "Dismissal and concert");
        Check(new[] { "drum", "trumpet", "trombone", "clarinet", "applause" }.All(k =>
            end.Neighbors.Any(n => n.Interaction?.Kind == k)), "Band stopped while clock held");
        Check(end.Neighbors.Count(n => n.Activity == "band" && bandDoors.Contains(n.Id) && bandWalk.Contains(n.Id)) == 4,
            "All four musicians must walk out of their own residences");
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
        Check(poses.Contains("closing") && announcements.ContainsKey("dinner") && guests.Count > 6 && poses.Contains("serving"),
            $"Evening closing or dinner rush missing ({guests.Count} customers)");
        town.Configure("weather", "rain");
        Watch(18.25, 15);
        Check(!poses.Contains("serving") && !poses.Contains("clearing"), "Dinner must move indoors when it rains");
        town.Configure("clearWeather", true);
        var midnight = Watch(0, 10).Moments!;
        Check(midnight.Any(m => m.Kind == "nightowl") && !midnight.Any(m => m.Id.StartsWith("event-day-") &&
            m.Kind is not ("nightowl" or "strays")), "Wrong schedule at midnight");
        town.Configure("time", 11.2);
        town.Configure("dayCycle", true);
        var moving = false;
        for (int i = 0; i < 1.8 / TownSimulation.TownHoursPerSecond; i++)
            moving |= town.Advance(.25).Moments!.Any(m => m.Kind == "lunch");
        Check(moving, "Running clock missed lunch");
        var inClass = new HashSet<int>();
        var sameClass = false;
        var shows = new HashSet<string>();
        var live = new HashSet<string>();
        for (int i = 0; i < 5 / TownSimulation.TownHoursPerSecond; i++)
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
        MovingDay();
        AfternoonStart();
        RecessClockChanges();
        RainDuringRecess();
        Console.WriteLine($"Saturday checks passed with {staff.Count} door visits.");
    }

    private static void SchoolAttendance()
    {
        var town = new TownSimulation(2046, true);
        town.Configure("people", 300);
        town.Configure("traffic", 0);
        town.Configure("eventFrequency", 0);
        town.Configure("sociability", 0);
        town.Configure("randomness", 1);
        Snapshot Seek(double hour)
        {
            town.Configure("time", hour);
            return town.Advance(0);
        }
        HashSet<int> Class() => town.Schedule.Duties.Values.Where(d => d.Kind == "pupil").Select(d => d.Actor).ToHashSet();
        Seek(7);
        var answers = town.ActiveResidents.Where(n => town.Brain.Routines(n.Id)[RoutineKind.School] != null)
            .ToDictionary(n => n.Id, n => town.Brain.Routines(n.Id)[RoutineKind.School]);
        var late = answers.Where(a => a.Value == "late").Select(a => a.Key).ToArray();
        var absent = answers.Where(a => a.Value == "absent").Select(a => a.Key).ToArray();
        var early = Class();
        Check(late.Length > 0 && absent.Length > 0 && early.Count + late.Length == 24 &&
            !early.Overlaps(late) && !early.Overlaps(absent), "Late departures need reserved desks and absences need replacements");
        Seek(7.25);
        Check(early.SetEquals(Class()), "A schedule refresh filled the reserved desks too early");
        Seek(7.5);
        Check(Class().Overlaps(late), "No delayed pupil joined the school walk");
        Seek(8);
        Check(Class().SetEquals(early.Concat(late)), "A delayed pupil lost a reserved desk");
        Seek(7.25);
        Check(!Class().Overlaps(late), "Rewinding to before a delayed departure left the pupil in class");
        Seek(5);
        var noon = Seek(12);
        var pupils = Class();
        Check(pupils.Count == 24 && !pupils.Overlaps(absent) &&
            pupils.All(id => noon.Neighbors[id] is { Activity: "pupil", Inside: true }),
            "A 5 AM to noon jump should place attending pupils in class");
        Check(answers.All(a => town.Brain.Routines(a.Key)[RoutineKind.School] == a.Value &&
            town.Brain.GetDecisionHistory(a.Key).Count(d => d.Trigger.Rule == "School attendance") == 1),
            "Clock edits repeated a pupil’s attendance draw");
    }

    private static void WalkingGroups()
    {
        var town = new TownSimulation(2046, true);
        town.Configure("people", 300);
        town.Configure("traffic", 24);
        town.Configure("eventFrequency", 0);
        town.Configure("time", 10);
        var previous = town.Advance(0);
        var crossed = new HashSet<int>();
        var cameBack = new HashSet<int>();
        var free = new Dictionary<int, List<double>>();
        // Sample individual fixed steps so that turning a corner or stopping
        // for a car between snapshots can't skew the measured step length.
        for (var tick = 0; tick < 200; tick++)
        {
            var frame = town.Advance(.05);
            foreach (var n in frame.Neighbors)
            {
                var prior = previous.Neighbors[n.Id];
                if (!n.Walking || n.State != "walking" || n.Appearance!.Category == "child") continue;
                var distance = Math.Sqrt(Math.Pow(n.X - prior.X, 2) + Math.Pow(n.Z - prior.Z, 2));
                Check(Math.Abs(n.Phase - prior.Phase - distance / .875) < .001, "Walking rhythm drifted from footsteps");
                if (!free.TryGetValue(n.Id, out var rates)) free[n.Id] = rates = [];
                rates.Add(distance / .05);
            }
            previous = frame;
        }
        var close = new Dictionary<(int, int), int>();
        var worst = 0;
        for (var tick = 0; tick < 1000; tick++)
        {
            var frame = town.Advance(.25);
            var classmates = frame.Neighbors.Where(n => n.Activity == "recess" && !n.Inside).ToArray();
            foreach (var pupil in classmates)
            {
                // Check the actual two-file walk and moving play poses. A quarter
                // second can span a turn, so test the occupied point at each sample.
                if (pupil.Z >= 60.9)
                {
                    var point = town.Resident(pupil.Id).Position;
                    var blocked = town.SceneGeometry.BlockingFixture(point, point);
                    Check(blocked is null, $"Pupil {pupil.Id} overlapped {blocked?.Id} during recess");
                }
                if (pupil.State == "crossing")
                {
                    if (pupil.Z > previous.Neighbors[pupil.Id].Z) crossed.Add(pupil.Id);
                    else if (pupil.Z < previous.Neighbors[pupil.Id].Z) cameBack.Add(pupil.Id);
                }
                foreach (var other in classmates)
                {
                    if (other.Id <= pupil.Id) continue;
                    var key = (pupil.Id, other.Id);
                    var dist = Math.Sqrt(Math.Pow(pupil.X - other.X, 2) + Math.Pow(pupil.Z - other.Z, 2));
                    if (dist >= .45) { close.Remove(key); continue; }
                    var count = close[key] = close.GetValueOrDefault(key) + 1;
                    worst = Math.Max(worst, count);
                }
            }
            previous = frame;
            if (crossed.Count > 0 && !frame.Neighbors.Any(n => n.Activity == "recess")) break;
        }
        Console.WriteLine($"Recess with traffic · {crossed.Count} crossed, {cameBack.Count} returned, longest close pass {worst * .25:F2}s");
        Check(worst <= 6, "Pupils remained crowded together on their walk");
        Check(free.Values.Any(r => r.Count > 30 && r.Max() > r.Min() * 1.12), "Walkers never changed pace");
        Check(crossed.Count >= 16 && cameBack.SetEquals(crossed), "Class failed to cross in both directions");
    }

    private static void MovingDay()
    {
        var day = new TownSimulation(1946, true);
        day.Configure("time", 6.5);
        day.Configure("eventFrequency", 0);
        day.Configure("speed", 4);
        day.Configure("dayCycle", true);
        var pupils = new HashSet<int>();
        var playing = new HashSet<int>();
        var returned = new HashSet<int>();
        var coming = new HashSet<int>();
        var quartet = new HashSet<int>();
        var dinner = false;
        var fullBand = 0;
        for (int i = 0; i < 13 / TownSimulation.TownHoursPerSecond; i++)
        {
            var step = day.Advance(.25);
            if (step.Time is >= 16 and < 17 &&
                step.Neighbors.Count(n => n.Activity == "band" && n.Interaction?.Id.StartsWith("day/gazebo/") == true) == 4)
                fullBand++;
            if (step.Time >= 18 && step.Moments!.Any(m => m.Kind == "dinner")) dinner = true;
            foreach (var n in step.Neighbors.Where(n => n.Active))
            {
                if (n is { Activity: "pupil", Inside: true })
                {
                    if (step.Time < 10) pupils.Add(n.Id);
                    if (playing.Contains(n.Id)) returned.Add(n.Id);
                }
                if (n.Activity == "recess" && n.Interaction != null && !n.Inside && n.Z > 70) playing.Add(n.Id);
                if (n.Activity != "band") continue;
                if (n.State == "Leaving home") coming.Add(n.Id);
                if (n.Interaction?.Id.StartsWith("day/gazebo/") != true) continue;
                Check(step.Time is >= 16 and < 17, "A musician played outside the concert");
                quartet.Add(n.Id);
            }
        }
        Console.WriteLine($"Moving day · {pupils.Count} at school, {playing.Count} at recess, {returned.Count} returned, {coming.Count} musicians left home, {quartet.Count} performed, {fullBand} seconds together");
        Check(playing.Count > 7 && playing.IsSubsetOf(pupils) && returned.SetEquals(playing), "School trip did not return its pupils");
        Check(fullBand >= 1 / TownSimulation.TownHoursPerSecond - 1 && quartet.SetEquals(coming), "Musicians missed their performance on the moving clock");
        Check(dinner, "Dinner missing on the moving clock");
    }

    private static void AfternoonStart()
    {
        var day = new TownSimulation(1946, true);
        day.Configure("speed", 4);
        day.Advance(.25); // Let the first held 3:30 PM frame start the walk.
        day.Configure("dayCycle", true);
        var samples = 0;
        for (int i = 0; i < 1.5 / TownSimulation.TownHoursPerSecond; i++)
        {
            var frame = day.Advance(.25);
            if (frame.Time is < 16 or >= 17) continue;
            samples++;
            Check(frame.Neighbors.Count(n => n.Activity == "band" &&
                n.Interaction?.Id.StartsWith("day/gazebo/") == true) == 4, "Quartet late after a 3:30 PM start");
            if (samples == 1)
            {
                var marks = day.Schedule.Duties.Values.Where(d => d.Kind is "band" or "audience").ToArray();
                Check(marks.Length == 10, "The quartet and six standing listeners need concert positions");
                foreach (var mark in marks)
                {
                    var approach = day.WalkPosition(day.WalkDetours.NearestWalkNode(mark.Target));
                    Check(day.SceneGeometry.WalkingPathClear(approach, mark.Target),
                        $"Blocked final approach for {mark.Kind} position {mark.Slot}");
                }
            }
        }
        Check(samples >= 1 / TownSimulation.TownHoursPerSecond - 1, "Afternoon clock did not cover the concert");
    }

    // Rain can send the front of the class back while others are still crossing.
    private static void RainDuringRecess()
    {
        var town = TownSimulation.CreateGame(2046);
        town.Configure("eventFrequency", 0);
        town.Configure("time", 10);
        town.Configure("people", 300);
        town.Configure("traffic", 80);
        town.Configure("dayCycle", false);
        var frame = town.Advance(0);
        var pupils = frame.Neighbors.Where(n => n.Activity == "recess").Select(n => n.Id).ToArray();
        for (var tick = 1; tick <= 2400; tick++)
        {
            if (tick == 680)
            {
                Check(pupils.Length == 24 && pupils.Any(i => frame.Neighbors[i].Z > 70), "Class did not leave for recess");
                town.Configure("weather", "rain");
            }
            frame = town.Advance(TownSimulation.FixedStep);
            if (tick > 680 && pupils.All(i => frame.Neighbors[i] is { Activity: "pupil", Inside: true })) return;
        }
        throw new InvalidOperationException("Pupils stalled on their way back in the rain");
    }

    private static void RecessClockChanges()
    {
        var town = new TownSimulation(2046, true);
        town.Configure("eventFrequency", 0);
        town.Configure("people", 300);
        town.Configure("traffic", 0);
        town.Configure("speed", 4);
        town.Configure("paused", true);
        town.Configure("time", 10);
        var frozen = town.Advance(0);
        Check(frozen.Neighbors.Count(n => n.Activity == "recess") == 24,
            "Jump to 10 AM did not start with a full classroom");
        Check(town.Advance(.25).Neighbors.SequenceEqual(frozen.Neighbors), "Pupils moved while paused");
        town.Configure("paused", false);
        for (var i = 0; i < 43; i++) town.Advance(.25);
        var outing = town.Advance(0);
        Check(outing.Moments!.Count(m => m.Kind == "recess") == 1 &&
            outing.Neighbors.Count(n => n.Activity == "recess" && n.Interaction != null) >= 16,
            "Recess needs one live event and a class at play");
        var save = town.ExportMemory();
        var loaded = new TownSimulation(2046, true);
        loaded.ImportMemory(save);
        Check(loaded.Advance(0).Neighbors.Any(n => n.Activity == "recess"), "Saved recess was not reconstructed");
        town.Configure("paused", true);
        town.Configure("weather", "rain");
        var rainy = town.Advance(0);
        Check(!rainy.Moments!.Any(m => m.Kind == "recess") && !rainy.Neighbors.Any(n => n.Activity == "recess" && n.Interaction != null),
            "Recess equipment retained after rain");
        town.Configure("time", 16);
        var concert = town.Advance(0);
        Check(!concert.Neighbors.Any(n => n.Activity == "recess" || n.Activity == "band"), "Stale outing or rainy band");
        town.Configure("people", 0);
        Check(!town.Advance(0).Moments!.Any(m => m.Kind is "recess" or "concert"), "Activity left without people");
        town.Configure("people", 300);
        town.Configure("clearWeather", true);
        town.Configure("time", 15.5);
        town.Configure("paused", false);
        for (var i = 0; i < 100; i++)
        {
            var frame = town.Advance(.25);
            var room = frame.Neighbors.Where(n => n.Interaction?.Id == "room/school").ToArray();
            Check(room.Count(n => n.Interaction?.Kind == "visitor") <= 24 &&
                room.Count(n => n.Interaction?.Kind == "worker") <= 2, "Classroom overflow");
        }
    }
}
