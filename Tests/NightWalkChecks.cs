using IsometricTownSimulation.Employment;
using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Rendering;
using IsometricTownSimulation.Residents;
using IsometricTownSimulation.Snapshots;
using IsometricTownSimulation.Transportation.Vehicles;
using IsometricTownSimulation.Venues;

namespace IsometricTownSimulation;

public sealed partial class TownSimulation
{
    private static void CheckNight(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private (HashSet<int> Unsteady, HashSet<int> Severe) CheckClosingSelection(HashSet<int> eligible)
    {
        var classified = Schedule.Duties.Values.Where(d => d.Visit?.ClosingUnsteady != null).ToArray();
        CheckNight(eligible.SetEquals(classified.Select(d => d.Actor)) && VenueVisits.LastCall.Guests.SetEquals(eligible),
            "Last call included somebody other than the adults still inside as guests.");
        var unsteady = classified.Where(d => d.Visit!.ClosingUnsteady == true).Select(d => d.Actor).ToHashSet();
        var severe = classified.Where(d => d.Visit!.SleepDuration > 0).Select(d => d.Actor).ToHashSet();
        CheckNight(unsteady.IsSubsetOf(eligible) && severe.IsSubsetOf(unsteady) &&
            (eligible.Count == 1 || unsteady.Count * 2 >= eligible.Count && unsteady.Count * 10 <= eligible.Count * 9) &&
            Math.Abs(severe.Count * 2 - unsteady.Count) <= 1, "The seeded shares are outside their integer bounds.");
        return (unsteady, severe);
    }

    internal void CheckLastCall()
    {
        Configure("time", 1);
        Configure("dayCycle", true);
        var frame = Advance(0);
        while (frame.Time < 2 - TownHoursPerSecond) frame = Advance(.25);
        var original = Schedule.Duties.Values.Where(d => d.Visit?.Building.Id == VenueVisits.Club && d.Slot >= 2).ToArray();
        CheckNight(original.Length >= 5, "Not enough natural patrons for the closing fixture.");
        // A patron already leaving and another still entering must not be classified.
        original[0].Visit!.Leaving = true;
        original[0].Visit!.Leg = 0;
        var arriving = neighbors[original[1].Actor];
        arriving.VisitStage = "entering";
        arriving.Wait = 1.2;
        arriving.Position = VenueVisits.Places[0].Doorstep;
        var eligible = original.Skip(2).Where(d => neighbors[d.Actor].VisitStage == "inside" && !d.Visit!.Leaving)
            .Select(d => d.Actor).ToHashSet();
        while (frame.Time < 2) frame = Advance(FixedStep / speed);
        var (unsteady, severe) = CheckClosingSelection(eligible);
        var scene = frame.Moments!.Single(m => m.Kind == BarClosing);
        CheckNight(scene.Person == null && new Point(scene.X, scene.Z) == VenueVisits.Places[0].Doorstep &&
            !frame.Moments!.Any(m => m.Kind == "nightowl"), "Closing reused the piano show or lost the entrance anchor.");
        CheckNight(PauseForMoment(scene.Id) is { TownEvent: true, Facing: 0 } visit && visit.X == scene.X && visit.Z == scene.Z &&
            Advance(.25).Elapsed == frame.Elapsed, "Visit from natural closing did not pause at the door.");
        Configure("paused", false);

        var walkers = new HashSet<int>();
        var waiting = new HashSet<int>();
        var inAisle = new HashSet<int>();
        for (var i = 0; i < 80; i++)
        {
            frame = Advance(.25);
            CheckNight(frame.Moments!.Where(m => m.Kind == BarClosing).All(m => m.Id == scene.Id),
                "The moving clock announced the same closing twice.");
            foreach (var d in Schedule.Duties.Values)
            {
                if (!eligible.Contains(d.Actor)) continue;
                if (d.Visit is { } v)
                {
                    var guest = frame.Neighbors[d.Actor];
                    CheckNight(guest.Activity == VenueVisits.Club && guest.Interaction?.Id == $"{VenueVisits.Club}/{d.Slot}",
                        "A closing guest disappeared before walking the aisle.");
                    if (v.Leaving) inAisle.Add(d.Actor);
                    if (d.Pose != "") waiting.Add(d.Actor);
                }
                if (d.WalkHome is not null) walkers.Add(d.Actor);
            }
            if (frame.Time < 3.5)
                CheckNight(frame.Neighbors[TownStaff.Publican].Interaction?.Kind == "barclean", "The owner lost his cleanup shift.");
        }
        CheckNight(walkers.SetEquals(unsteady) && inAisle.SetEquals(eligible) && waiting.Count >= 3 &&
            GetIncidents().Any(i => i.Id == scene.Id && i.Resolved) && PauseForMoment(scene.Id) == null && !paused,
            "Closing did not resolve with the original crowd after the aisle cleared.");
        Console.WriteLine($"Natural closing: {eligible.Count} guests, {unsteady.Count} unsteady, {severe.Count} with both stops.");
    }

    internal static void CheckClosingShortcut()
    {
        var sizes = new HashSet<int>();
        TownSimulation? full = null;
        HashSet<int>? unsteady = null, severe = null;
        for (var seed = 1946; seed < 1964 && (full == null || sizes.Count < 3); seed++)
        {
            var town = new TownSimulation(seed, true);
            town.Configure("people", 120);
            town.Configure("traffic", 0);
            town.Configure("eventFrequency", 0);
            town.Configure("speed", 4);
            var unfolds = seed % 2 == 0;
            town.Configure("dayCycle", unfolds);
            town.Configure("paused", true);
            // Direct configuration at the same hour is not a request for a crowd.
            if (seed % 2 == 0)
            {
                town.Configure("time", 2);
                CheckNight(!town.Advance(0).Moments!.Any(m => m.Kind == BarClosing), "Direct Configure(time) staged a crowd.");
            }
            town.Configure(BarClosing, true);
            var staged = town.Advance(.25);
            var guests = staged.Neighbors.Where(n => n.Inside && n.Interaction?.Id.StartsWith(VenueVisits.Club + "/") == true &&
                n.Id != TownStaff.Publican).Select(n => n.Id).ToHashSet();
            var (dizzy, sleepy) = town.CheckClosingSelection(guests);
            var scene = staged.Moments!.Single(m => m.Kind == BarClosing);
            CheckNight(town.dayCycle == unfolds, "Selecting the closing scene changed whether the calendar runs.");
            CheckNight(staged.Paused && staged.Time == 2 && staged.Elapsed == 0 && guests.Count == 10 &&
                town.Schedule.Duties.Values.All(d => d.Visit is null or { Drinks: 0, ServedAt: < 0 }) &&
                staged.Neighbors[TownStaff.Publican].Interaction?.Kind == "barclean",
                "The shortcut did not stage ten guests and preserve the owner, or it spent time on service.");
            town.Configure(BarClosing, true);
            var repeat = town.Advance(.35);
            var (sameDizzy, sameSleepy) = town.CheckClosingSelection(guests);
            CheckNight(town.dayCycle == unfolds && repeat.Elapsed == staged.Elapsed &&
                repeat.Moments!.Single(m => m.Kind == BarClosing) == scene &&
                repeat.Neighbors.SequenceEqual(staged.Neighbors) && sameDizzy.SetEquals(dizzy) && sameSleepy.SetEquals(sleepy),
                "Reselecting closing while paused changed the clock mode, rerolled the crowd or restarted the event.");
            sizes.Add(dizzy.Count);
            if (sleepy.Count == 5 && full == null) (full, unsteady, severe) = (town, dizzy, sleepy);
        }
        CheckNight(full != null && sizes.Count >= 3, "The seed sweep did not exercise varying shares and the five-sleeper case.");
        full!.CheckSidewalkSleep(unsteady!, severe!);
        CheckClosingRetirement();
    }

    private void CheckSidewalkSleep(HashSet<int> unsteady, HashSet<int> severe)
    {
        var scene = GetIncidents().Single(m => m.Kind == BarClosing);
        CheckNight(PauseForMoment(scene.Id) is { TownEvent: true }, "Staged bulletin does not support Visit.");
        Configure("dayCycle", false);
        Configure("paused", false);
        var sick = new Dictionary<int, Point>();
        var recovered = new HashSet<int>();
        var walkedFarther = new HashSet<int>();
        var fell = new HashSet<int>();
        var slept = new Dictionary<int, (Point Position, double Since)>();
        var woke = new HashSet<int>();
        var staggered = new HashSet<int>();
        var home = new HashSet<int>();
        var maxAsleep = 0;
        var walkedDetour = false;
        var marks = new HashSet<int>();
        while (elapsed < 650 && home.Count < severe.Count)
        {
            var frame = Advance(.125);
            var sleepers = new List<Point>();
            foreach (var id in unsteady)
            {
                var guest = frame.Neighbors[id];
                CheckNight(guest.VehicleId == null && !Intelligence!.Custody.ContainsKey(id) &&
                    Police.Run?.People.Contains(id) != true, "Staged patron entered a vehicle or was arrested.");
                if (frame.Apartments![id].Sleeping && Homes.Households[id].Hangover && home.Add(id))
                    CheckNight(woke.Contains(id) && neighbors[id].Node == Homes.Households[id].Door && !frame.Apartments![id].Lit &&
                        Inspect($"person-{id}", false)?.StoryReason?.Contains("hangover") == true,
                        "Hangover sleep did not start physically at the patron's own darkened home.");
                if (guest.Interaction is not { } pose || guest.Activity != "nightwalk") continue;
                var point = new Point(guest.X, guest.Z);
                switch (pose.Kind)
                {
                    case "stagger" when guest.Walking:
                        staggered.Add(id);
                        if (recovered.Contains(id) && !fell.Contains(id) && point.Distance(sick[id]) > .3) walkedFarther.Add(id);
                        break;
                    case "sick":
                        CheckNight(severe.Contains(id) && !Courtesy.OnRoad(point) && !guest.Walking && !guest.Inside &&
                            (!sick.TryGetValue(id, out var first) || first == point && !recovered.Contains(id)),
                            "Wrong patron, unsafe curb or multiple bouts of sickness.");
                        sick.TryAdd(id, point);
                        break;
                    case "recover":
                        CheckNight(sick.GetValueOrDefault(id) == point, "Recovery did not occur at the first curb.");
                        recovered.Add(id);
                        break;
                    case "collapse":
                        CheckNight(walkedFarther.Contains(id) && point.Distance(VenueVisits.Places[0].Doorstep) >
                            sick[id].Distance(VenueVisits.Places[0].Doorstep) && point.Distance(sick[id]) > 1.5,
                            "The patron did not walk farther to a distinct sidewalk mark before collapsing.");
                        fell.Add(id);
                        break;
                    case "passedout":
                        CheckNight(fell.Contains(id) && !Courtesy.OnRoad(point) && !guest.Walking && !guest.Inside &&
                            !neighbors[id].Crossing && Math.Abs(Math.Cos(guest.Yaw)) < .01 &&
                            (!slept.TryGetValue(id, out var nap) || nap.Position == point), "Unsafe or moving sidewalk sleeper.");
                        slept.TryAdd(id, (point, elapsed));
                        sleepers.Add(point);
                        break;
                    case "sittingup" when woke.Add(id):
                        CheckNight(slept.TryGetValue(id, out var rest) && rest.Position == point &&
                            (elapsed - rest.Since) * TownHoursPerSecond is >= 1.99 and <= 5.01,
                            "A sidewalk nap lasted outside two to five elapsed town hours.");
                        break;
                }
            }
            foreach (var mark in frame.GroundMarks!) marks.Add(mark.Id);
            maxAsleep = Math.Max(maxAsleep, sleepers.Count);
            if (!walkedDetour && sleepers.Count == severe.Count)
            {
                CheckSleeperDetours(sleepers);
                walkedDetour = true;
                Configure("paused", true);
                var held = Advance(0);
                Configure(BarClosing, true);
                var same = Advance(.25);
                CheckNight(same.Time == 2 && same.Elapsed == held.Elapsed && same.Paused &&
                    same.Neighbors.SequenceEqual(held.Neighbors) && same.GroundMarks!.SequenceEqual(held.GroundMarks!) &&
                    GetIncidents().Single(m => m.Kind == BarClosing) is { Resolved: true } past && past.Id == scene.Id,
                    "A paused or repeated Visit restarted the cleared crowd or moved the sleepers.");
                Configure("paused", false);
            }
        }
        CheckNight(home.SetEquals(severe) && woke.SetEquals(severe) && sick.Keys.ToHashSet().SetEquals(severe) &&
            marks.Count == severe.Count && staggered.SetEquals(unsteady) && maxAsleep == 5 && walkedDetour,
            $"Incomplete sequence: {home.Count} home, {woke.Count} woke, {marks.Count} marks, {maxAsleep} concurrent sleepers");
        for (var i = 0; i < 65; i++) Advance(.25);
        CheckNight(ClockHour == 2 && severe.All(id => Homes.Households[id].Hangover), "Elapsed time released a held 2 AM hangover.");
        Configure("dayCycle", true);
        while (ClockHour < 12)
        {
            var frame = Advance(.25);
            if (frame.Time < 12)
                CheckNight(severe.All(id => frame.Apartments![id] is { Sleeping: true, Lit: false } && frame.Neighbors[id].VehicleId == null),
                    $"A guest left the darkened bedroom before noon at {frame.Time}.");
        }
        CheckNight(severe.All(id => !Homes.Households[id].Hangover && !Intelligence!.Assigned(id)),
            "At noon, guests did not return to normal decision-making.");
        Console.WriteLine("Bulletin closing: seeded shares, five simultaneous sleepers, clear detours, dark homes and noon release.");
    }

    private void CheckSleeperDetours(List<Point> sleepers)
    {
        var z = sleepers[0].Z;
        foreach (var direction in new[] { -1, 1 })
        {
            var end = new Point(direction * 14.9, z);
            var passer = new Resident { Id = -1, Pace = 1, Position = new(-end.X, end.Z) };
            for (var tick = 0; tick < 800 && passer.Position.Distance(end) > .06; tick++)
            {
                if (!NightWalks.SkirtSleeper(passer, end, FixedStep))
                    passer.Position += (end - passer.Position).Normalized * FixedStep;
                CheckNight(!Courtesy.OnRoad(passer.Position) && sleepers.All(spot =>
                    SceneGeometry.SceneClearance(spot - new Point(1.32, 0), spot + new Point(1.32, 0), passer.Position) >= .65),
                    $"Detour {direction} at ({passer.Position.X:F3}, {passer.Position.Z:F3}) did not clear " +
                    string.Join(", ", sleepers.Select(p => $"({p.X:F3}, {p.Z:F3})")) + ".");
            }
            CheckNight(passer.Position.Distance(end) <= .06, "Sleepers blocked foot traffic in one direction.");
        }
    }

    private static void CheckClosingRetirement()
    {
        var town = CreateGame(1946);
        town.Configure("eventFrequency", 0);
        town.Configure("speed", 4);
        Resident? crossing = null;
        Car? moving = null;
        for (var i = 0; i < 80 && (crossing == null || moving == null); i++)
        {
            town.Advance(.25);
            crossing = town.neighbors.FirstOrDefault(n => n.Crossing);
            moving = town.Visitors.ActiveRoadUsers().FirstOrDefault(c => c.Trip && c.Velocity > 0);
        }
        CheckNight(crossing != null && moving != null, "Missing a real crossing or vehicle trip for the seek.");
        var pedestrian = crossing!.Position;
        var route = moving!.Route;
        var carPosition = moving.Position;
        town.Configure("paused", true);
        town.Configure("dayCycle", false);
        town.Configure(BarClosing, true);
        town.Advance(.25);
        CheckNight(crossing.Crossing && crossing.Position == pedestrian && moving.Trip && moving.Route == route &&
            moving.Position == carPosition, "The bulletin shortcut interrupted a live crossing or vehicle trip.");

        Snapshot StartNap()
        {
            town.Configure(BarClosing, true);
            town.Configure("paused", false);
            var frame = town.Advance(0);
            for (var i = 0; i < 100 && !frame.Neighbors.Any(n => n.Interaction?.Kind == "passedout"); i++)
                frame = town.Advance(.25);
            CheckNight(frame.Neighbors.Any(n => n.Interaction?.Kind == "passedout"), "No sidewalk nap to retire.");
            town.Configure("paused", true);
            return frame;
        }
        static bool StaleWalk(Snapshot frame) => frame.Neighbors.Any(n => n.Active && n.Interaction?.Id.StartsWith("nightwalk/") == true);

        StartNap();
        town.Configure("time", 11);
        var held = town.Advance(0);
        CheckNight(!StaleWalk(held) && !held.Moments!.Any(m => m.Kind == BarClosing) && !town.Homes.Households.Any(h => h.Hangover),
            "A different clock time retained closing poses or recovery.");
        StartNap();
        town.Configure("people", 0);
        held = town.Advance(0);
        CheckNight(!StaleWalk(held) && !town.Schedule.Duties.Values.Any(d => d.WalkHome != null),
            "Inactive residents kept sidewalk reservations.");
        town.Configure("people", 120);
        town.Configure("time", 11);
        town.Advance(0);
        StartNap();
        town.ImportMemory(town.ExportMemory());
        held = town.Advance(0);
        CheckNight(!StaleWalk(held) && !held.Moments!.Any(m => m.Kind == BarClosing) && !town.Homes.Households.Any(h => h.Hangover),
            "A reload resurrected transient closing state.");

        town.Configure("traffic", 0);
        var snooze = StartNap();
        var late = snooze.Neighbors.First(n => n.Interaction?.Kind == "passedout").Id;
        // Model a delayed trip: cross noon on the forward calendar while the
        // physical walker is still outside, then let that walk finish normally.
        town.Configure("dayCycle", true);
        town.AdvanceClock(10.5 / TownHoursPerSecond);
        town.Configure("dayCycle", false);
        town.Configure("paused", false);
        var walker = town.neighbors[late];
        var reachedDoor = false;
        for (var i = 0; i < 600 && town.Schedule.Duties.ContainsKey(late); i++)
        {
            town.Advance(walker.VisitStage == "entering" ? FixedStep / town.speed : .25);
            reachedDoor |= walker.Node == town.Homes.Households[late].Door && walker.VisitStage == "inside";
            CheckNight(!town.Homes.Households[late].Hangover, "A late arrival slept until the following noon.");
        }
        CheckNight(reachedDoor && !town.Schedule.Duties.ContainsKey(late),
            $"A late patron did not finish walking home: {walker.State}, {walker.Position.X:F2}, {walker.Position.Z:F2}.");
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
            Check(frame.Elapsed == 0 && Schedule.Duties.Values.All(d => d.Visit is null or { Drinks: 0, ServedAt: < 0 }),
                "A clock edit served a drink");
        }
        var initial = Schedule.Duties.Values.Where(d => d.Visit?.Station.Task == "toast").Select(d => d.Actor).ToHashSet();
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
                var guest = Schedule.Duties.Values.Single(d => d.Pose == "sick");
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
            foreach (var d in Schedule.Duties.Values)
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
                        Society.NearbyCars(spot, 5).All(c => Society.VehicleClearance(spot, c) > .35),
                        "Curb stop strayed off its reserved spot");
                    if (shortcut == null)
                    {
                        shortcut = action.Id;
                        var story = Inspect($"person-{n.Id}", false)!;
                        Check(story.Behavior == "Sick at the curb" && story.Destination == Intelligence!.Residents[n.Id].Home.Name,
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
                if (neighbors[id].Node == Homes.Households[id].Door && neighbors[id].VisitStage == "inside") home.Add(id);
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
