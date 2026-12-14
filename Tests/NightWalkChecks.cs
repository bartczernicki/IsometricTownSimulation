namespace Americana.Simulation;

public sealed partial class TownSimulation
{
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
        Check(initial.Count == 4, "Expected four adults at the Night Owl counter");
        var completed = new HashSet<int>();
        var served = new HashSet<(int Actor, int Drink)>();
        var walkers = new HashSet<int>();
        var home = new HashSet<int>();
        var poses = new HashSet<string>();
        var sick = new HashSet<int>();
        string? shortcut = null;
        Configure("paused", false);
        for (var i = 0; i < 1250; i++)
        {
            var s = Advance(.05);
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
        Console.WriteLine($"Night Owl: {walkers.Count} walks, {sick.Count} curb stops, {home.Count} arrivals, {string.Join(", ", poses)}.");
        Check(initial.IsSubsetOf(walkers) && walkers.Count >= 5, "Held midnight did not rotate all four stools");
        Check(poses.IsSupersetOf(["stagger", "sick", "recover", "steady"]) && home.Count > 0,
            "Incomplete walk or recovery");
        Check(shortcut != null && PauseForMoment(shortcut) == null && !paused, "Expired bubble paused the town");
        Configure("people", 12);
        Configure("time", 11);
        var after = Advance(0);
        Check(!after.Moments!.Any(m => m.Kind == "stagger") &&
            !after.Neighbors.Any(n => n.Active && n.Interaction?.Id.StartsWith("nightwalk/") == true),
            "A skipped evening retained a stale departure");
    }
}
