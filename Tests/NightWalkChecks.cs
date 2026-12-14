namespace Americana.Simulation;

public sealed partial class TownSimulation
{
    internal void CheckLastCall()
    {
        Configure("time", 1);
        Configure("dayCycle", true);
        var served = new HashSet<int>();
        var walkers = new Dictionary<int, double>();
        var waiting = new HashSet<int>();
        var inAisle = new HashSet<int>();
        var poses = new HashSet<string>();
        for (var i = 0; i < 88; i++)
        {
            var frame = Advance(.25);
            foreach (var d in duties.Values)
            {
                if (d.Visit?.Drinks == 3) served.Add(d.Actor);
                if (frame.Time >= 2 && d.Visit?.Building.Id == Club && d.Actor != TownStaff.Publican &&
                    neighbors[d.Actor].Node == venues[0].Door && neighbors[d.Actor].VisitStage == "inside")
                {
                    var guest = frame.Neighbors[d.Actor];
                    if (guest.Activity != Club || guest.Interaction?.Id != $"{Club}/{d.Slot}" ||
                        guest.Interaction.Kind != (d.Visit.Leaving ? "aisle" : d.Visit.Station.Task))
                        throw new InvalidOperationException("Guest disappeared inside the closed bar.");
                    if (d.Visit.Leaving) inAisle.Add(d.Actor);
                    else waiting.Add(d.Actor);
                }
                if (d.WalkHome == null) continue;
                if (d.WalkHome.SleepDuration > 0) poses.Add(d.Pose);
                if (frame.Time < 2 || !served.Contains(d.Actor))
                    throw new InvalidOperationException("A last-call patron left early or without finishing three rounds.");
                walkers.TryAdd(d.Actor, frame.Elapsed);
            }
        }
        if (walkers.Count is < 7 or > 8 || walkers.Values.Max() - walkers.Values.Min() < 4)
            throw new InvalidOperationException($"Expected 75% of last-call guests to stagger. Saw {walkers.Count} at {string.Join(", ", walkers.Values)}.");
        if (waiting.Count(id => served.Contains(id)) < 4 || !walkers.Keys.All(inAisle.Contains))
            throw new InvalidOperationException("Lost a last-call drinker while waiting for or walking down the aisle.");
        Console.WriteLine("Three quarters of closing guests staggered out after three rounds.");
        CheckSidewalkSleep(poses);
    }

    private void CheckSidewalkSleep(HashSet<string> poses)
    {
        var sleepers = duties.Values.Where(d => d.WalkHome?.SleepDuration > 0)
            .ToDictionary(d => d.Actor, d => d.WalkHome!);
        if (sleepers.Count != 2)
            throw new Exception($"Expected two sleepers among the last-call guests, found {sleepers.Count}.");
        var asleep = new Dictionary<int, double>();
        var woke = new HashSet<int>();
        var home = new HashSet<int>();
        var start = elapsed;
        while (elapsed - start < 660 && home.Count < sleepers.Count)
        {
            // A late arrival can immediately head back out for work. Sample
            // every tick at the door so even a very short visit is visible.
            var arriving = sleepers.Keys.Any(id => !home.Contains(id) && neighbors[id].VisitStage == "entering");
            var frame = Advance(arriving ? FixedStep / speed : .125);
            foreach (var (id, walk) in sleepers)
            {
                if (home.Contains(id)) continue;
                var n = frame.Neighbors[id];
                if (n.VehicleId.HasValue || intelligence!.Custody.ContainsKey(id) ||
                    policeRun?.People.Contains(id) == true)
                    throw new Exception("A sleeping guest was claimed by a vehicle or the closing patrol");
                if (n.Inside && neighbors[id].Node == homes[id].Door) { home.Add(id); continue; }
                if (n.Activity != "nightwalk")
                    throw new Exception($"Guest {id} started {n.Activity} before reaching home");
                if (n.Interaction is not { } pose) continue;
                poses.Add(pose.Kind);
                if (pose.Kind == "passedout")
                {
                    if (walk.Curb is not { } spot || neighbors[id].Position.Distance(spot) > .03 || n.Walking ||
                        OnRoad(spot) || neighbors[id].Crossing || n.Inside || Math.Abs(Math.Cos(n.Yaw)) > .01)
                        throw new Exception("Unstable or unsafe resting position");
                    if (asleep.TryAdd(id, walk.Stopped + Stumble + Fall))
                    {
                        var passerby = new Neighbor { Id = -1, Pace = 1, Position = spot - new Point(2.1, 0) };
                        var end = spot + new Point(2.1, 0);
                        for (var step = 0; step < 160 && passerby.Position.Distance(end) > .06; step++)
                        {
                            if (!SkirtSleeper(passerby, end, FixedStep))
                                passerby.Position += (end - passerby.Position).Normalized * FixedStep;
                            if (SceneClearance(spot - new Point(1.2, 0), spot + new Point(1.2, 0), passerby.Position) < .66 ||
                                OnRoad(passerby.Position)) throw new Exception("A pedestrian stepped on the sleeper or into traffic");
                        }
                        if (passerby.Position.Distance(end) > .06) throw new Exception("The sleeping guest blocked foot traffic");
                        Configure("paused", true);
                        var held = Advance(.2);
                        if (held.Elapsed != frame.Elapsed || held.Neighbors[id].Interaction != pose ||
                            Inspect($"person-{id}", false)?.Behavior != "Passed out on the sidewalk")
                            throw new Exception("Sleep changed during a pause or disappeared from the card");
                        Configure("paused", false);
                    }
                }
                if (pose.Kind == "sittingup" && woke.Add(id) &&
                    (!asleep.TryGetValue(id, out var since) || Math.Abs(elapsed - since - walk.SleepDuration) > .51 ||
                        walk.SleepDuration * TownHoursPerSecond is < 3 or > 4))
                    throw new Exception("Guest did not sleep for three to four town hours");
                if (walk.Woke && n.Walking && !n.Inside && neighbors[id].VisitStage == "" && pose.Kind != "stagger")
                    throw new Exception("Guest lost the unsteady gait after waking");
            }
        }
        if (home.Count != 2 || woke.Count != 2 || !poses.IsSupersetOf(["steady", "collapse", "passedout", "sittingup", "stagger"]))
            throw new Exception($"Incomplete recovery. {woke.Count} woke and {home.Count} arrived. Saw {string.Join(", ", poses)}. " +
                string.Join(", ", sleepers.Keys.Select(id => $"{id} {neighbors[id].State} {neighbors[id].Position.X}, {neighbors[id].Position.Z}")));
        Console.WriteLine("Two last-call guests slept on clear pavement and staggered home after three to four hours.");
    }

    internal void CheckNightWalks()
    {
        static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        Configure("paused", true);
        foreach (var h in new[] { 0, 20, 0 })
        {
            Configure("time", h);
            var frame = Advance(.25);
            Check(frame.Elapsed == 0 && duties.Values.All(d => d.Visit is null or { Drinks: 0, ServedAt: < 0 }),
                "A clock edit served a drink");
        }
        var initial = duties.Values.Where(d => d.Visit?.Station.Task == "toast").Select(d => d.Actor).ToHashSet();
        Check(initial.Count == 4, "Expected four adults at Ott’s Bar counter");
        var completed = new HashSet<int>();
        var served = new HashSet<(int Actor, int Drink)>();
        var walkers = new HashSet<int>();
        var home = new HashSet<int>();
        var poses = new HashSet<string>();
        var sick = new HashSet<int>();
        var marks = new Dictionary<int, (GroundMark Mark, double Impact)>();
        string? shortcut = null;
        Configure("paused", false);
        for (var i = 0; i < 1580; i++)
        {
            var s = Advance(.05);
            foreach (var mark in s.GroundMarks!)
            {
                if (marks.ContainsKey(mark.Id)) continue;
                var guest = duties.Values.Single(d => d.Pose == "sick");
                var n = s.Neighbors[guest.Actor];
                Check(guest.Progress is >= .39 and < .45 && mark.X == n.X && Math.Abs(mark.Z - n.Z - .85) < .001,
                    "Curb mark did not land ahead of the walker at first impact");
                marks.Add(mark.Id, (mark, guest.WalkHome!.Stopped + .39 * 4));
            }
            foreach (var (original, impact) in marks.Values)
            {
                var current = s.GroundMarks!.SingleOrDefault(m => m.Id == original.Id);
                var age = (s.Elapsed - impact) * TownHoursPerSecond;
                Check(age >= 4 ? current == null :
                    current != null && original.Opacity == 1 && current.X == original.X && current.Z == original.Z &&
                    Math.Abs(current.Opacity - Math.Min(1, (4 - age) * 2)) < .0001,
                    "Curb mark moved, expired early, or faded outside the last half hour");
            }
            var stops = 0;
            foreach (var d in duties.Values)
            {
                var n = s.Neighbors[d.Actor];
                if (d.Visit is { } visit)
                {
                    if (visit.Station.Task != "toast")
                    {
                        Check(visit.Drinks == 0 && visit.ServedAt < 0, "Staff or supper guest received a round");
                        continue;
                    }
                    Check(n.Appearance!.Category != "child" && visit.Drinks <= 3, "Ineligible guest at the bar");
                    if (visit.ServedAt >= 0 && served.Add((d.Actor, visit.Drinks)))
                    {
                        var b = s.Neighbors.Single(x => x.Active && x.Interaction?.Kind == "bartender");
                        // Four movement ticks per frame. After handing over a
                        // glass, the bartender may have started the next trip.
                        var movedSincePour = 1.6 * (elapsed - visit.ServedAt);
                        Check(n.Inside && Math.Abs(b.X - n.X) <= .01 + movedSincePour && n.Interaction?.Kind == "toast",
                            "A glass was served away from the occupied stool");
                    }
                    if (visit.Drinks == 3)
                    {
                        Check(Enumerable.Range(0, 3).All(j => served.Contains((d.Actor, j))), "Three drinks without three handoffs");
                        completed.Add(d.Actor);
                    }
                }
                if (d.WalkHome is null) continue;
                walkers.Add(d.Actor);
                Check(completed.Contains(n.Id) && n.VehicleId == null && n.Appearance!.Category != "child", "Invalid walk home");
                if (n.Interaction is not { } action) continue;
                poses.Add(action.Kind);
                Check(s.Moments!.Count(m => m.Kind == "stagger" && m.Person == n.Id && m.Id == action.Id) == 1,
                    "Missing or duplicate everyday departure bubble");
                if (action.Kind == "sick")
                {
                    sick.Add(n.Id);
                    stops++;
                    Check(!n.Walking && !neighbors[n.Id].Crossing && d.WalkHome.Curb is Point spot &&
                        spot.Distance(neighbors[n.Id].Position) < .03 &&
                        NearbyCars(spot, 5).All(c => VehicleClearance(spot, c) > .35),
                        "Curb stop strayed off its reserved spot");
                    if (shortcut == null)
                    {
                        shortcut = action.Id;
                        var story = Inspect($"person-{n.Id}", false)!;
                        Check(story.Behavior == "Sick at the curb" && story.Destination == intelligence!.Residents[n.Id].Home.Name,
                            "The story lost the walker's condition or destination");
                        Check(PauseForMoment(shortcut) is { TownEvent: false } shot && shot.X == n.X && shot.Z == n.Z,
                            "The departure bubble did not follow the walker");
                        var held = Advance(.25);
                        Check(held.Paused && held.Elapsed == s.Elapsed && held.Neighbors[n.Id].Interaction == action,
                            "Visiting a departure advanced it");
                        Configure("paused", false);
                    }
                }
            }
            Check(stops <= 1, "Two curb stops overlapped");
            foreach (var id in walkers)
                if (neighbors[id].Node == homes[id].Door && neighbors[id].VisitStage == "inside") home.Add(id);
        }
        Console.WriteLine($"Ott’s Bar: {walkers.Count} walks, {sick.Count} curb stops, {home.Count} arrivals, {string.Join(", ", poses)}.");
        Check(initial.IsSubsetOf(walkers) && walkers.Count >= 12, "Held midnight did not rotate the four stools often enough");
        Check(marks.Count >= 2 && marks.Count == sick.Count, "Expected one independent stain per curb stop");
        Check(poses.IsSupersetOf(["stagger", "sick", "recover", "steady"]) && home.Count > 0,
            "Incomplete walk or recovery");
        Check(shortcut != null && PauseForMoment(shortcut) == null && !paused, "Expired bubble paused the town");
        Configure("paused", true);
        var before = Advance(0);
        Configure("people", 12);
        Configure("time", 11);
        var after = Advance(0);
        Check(before.GroundMarks!.Length > 0 && before.GroundMarks!.SequenceEqual(after.GroundMarks!),
            "Pausing, changing population, or skipping to morning removed a fresh stain");
        Check(!after.Moments!.Any(m => m.Kind == "stagger") &&
            !after.Neighbors.Any(n => n.Active && n.Interaction?.Id.StartsWith("nightwalk/") == true),
            "A skipped evening retained a stale departure");
        Configure("paused", false);
        Configure("dayCycle", true);
        var first = marks[after.GroundMarks![0].Id];
        var fading = false;
        do
        {
            after = Advance(.25);
            var age = (after.Elapsed - first.Impact) * TownHoursPerSecond;
            var current = after.GroundMarks!.SingleOrDefault(m => m.Id == first.Mark.Id);
            if (age >= 4)
            {
                Check(current == null && fading && after.GroundMarks!.Length > 0,
                    "First stain did not disappear independently four game hours after impact");
                break;
            }
            if (age > 3.5)
            {
                fading = true;
                Check(current != null && Math.Abs(current.Opacity - (4 - age) * 2) < .0001,
                    "Stain did not fade over the final 30 minutes");
            }
        } while (after.Elapsed < first.Impact + 4 / TownHoursPerSecond);
    }
}
