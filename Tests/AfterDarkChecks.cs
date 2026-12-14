using Americana.Simulation;

internal static class AfterDarkChecks
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private static TownSimulation Town(int people = 300)
    {
        var town = new TownSimulation(1946, true);
        town.Configure("eventFrequency", 0);
        town.Configure("people", people);
        town.Configure("speed", 4);
        return town;
    }

    private static TownSimulation.NeighborPose[] InRoom(TownSimulation.Snapshot s, string site, int? count = null)
    {
        var guests = s.Neighbors.Where(n => n.Active && n.Interaction?.Id.StartsWith(site + "/") == true).ToArray();
        if (count.HasValue) Check(guests.Length == count, $"Expected {count} at {site} at hour {s.Time} but found {guests.Length}");
        var seats = new HashSet<string>();
        foreach (var n in guests)
        {
            Check(n.Inside && n.VehicleId == null && !s.Apartments![n.Id].Occupied && n.Appearance!.Category != "child",
                $"Invalid visitor {n.Id} at {site}");
            Check(seats.Add(n.Interaction!.Id), $"Double booked {n.Interaction.Id}");
            Check(Math.Abs(n.Interaction.X - n.X) + Math.Abs(n.Interaction.Z - n.Z) < .01, "Detached pose");
        }
        return guests;
    }

    private static void CrossingAtBedtime()
    {
        // Start with real afternoon crossings, then skip the evening and
        // resume the day cycle. A long school walk must not restart at midnight.
        var town = Town(240);
        var afternoon = town.Advance(.35);
        var kids = afternoon.Neighbors.Where(n => n.Active && n.Appearance?.Category == "child" &&
            n.State == "crossing").ToArray();
        Check(kids.Length > 0, "No afternoon crossing in the bedtime fixture");
        town.Configure("paused", true);
        town.Configure("time", 23.6);
        var held = town.Advance(0);
        Check(kids.All(n => held.Neighbors[n.Id] is { Inside: false } p && p.X == n.X && p.Z == n.Z),
            "The clock jump interrupted a live crossing");
        town.Configure("dayCycle", true);
        town.Configure("paused", false);
        for (var i = 0; i < 97; i++) held = town.Advance(.25);
        Check(kids.All(n => held.Apartments![n.Id].Sleeping), "A child restarted the afternoon trip after midnight");
    }

    private static void NewSeedAfterMidnight()
    {
        foreach (var paused in new[] { false, true })
        {
            var town = new TownSimulation(2016, true);
            town.Configure("people", 120);
            town.Configure("traffic", 20);
            town.Configure("time", 1.2);
            town.Configure("dayCycle", true);
            town.Configure("paused", paused);
            var first = town.Advance(0);
            Check(first.Elapsed == 0 && first.Apartments!.Count(r => r.Sleeping) > 75 &&
                !first.Neighbors.Any(n => n.Active && n.Appearance?.Category == "child" && !n.Inside),
                "A replacement seed forgot the hour before its first tick");
            InRoom(first, "tavern", 12);
        }
    }

    private static void ClockAndPopulation()
    {
        var town = Town();
        town.Configure("paused", true);
        var first = town.Advance(0);
        Check(first.Neighbors.Select(n => n.Name).Distinct().Count() == 300, "Duplicated resident names");
        TownSimulation.Snapshot Clock(double hour)
        {
            town.Configure("time", hour);
            var state = town.Advance(.35);
            Check(state.Paused && state.Elapsed == first.Elapsed, "Clock control spent simulation time");
            Check(state.Neighbors.Where(n => n.Active).All(n => n.Revision >= first.Neighbors[n.Id].Revision),
                "Journey revision went backwards");
            return state;
        }
        var dusk = Clock(20);
        InRoom(dusk, "tavern", 8);
        Check(dusk.Neighbors.Any(n => n.Interaction?.Kind == "balcony"), "Empty balconies at dusk");
        var balcony = dusk.Neighbors.First(n => n.Interaction?.Kind == "balcony");
        town.Configure("weather", "rain");
        var wet = town.Advance(0);
        Check(wet.Neighbors[balcony.Id].Interaction is null && wet.Apartments![balcony.Id].Lit &&
            !wet.Neighbors[balcony.Id].State.Contains("balcony") && town.Inspect($"person-{balcony.Id}", false)!.Behavior != "On the balcony",
            "Paused tenant left outside or story stale in rain");
        town.Configure("clearWeather", true);
        var midnight = Clock(0);
        var show = midnight.Moments!.Single(m => m.Kind == "nightowl");
        var club = InRoom(midnight, "tavern", 12);
        Check(midnight.Strays!.Count(p => p.Kind == "cat") == 2 && midnight.Strays!.Count(p => p.Kind == "dog") == 2, "Missing pets");
        Check(Clock(24).Moments!.Single(m => m.Kind == "nightowl").Id == show.Id, "Second midnight announcement");
        foreach (var n in club)
            Check(town.Inspect($"person-{n.Id}", false)?.Behavior != "tavern", "Generic club story");
        town.Configure("people", 0);
        var empty = town.Advance(0);
        Check(!empty.Apartments!.Any(r => r.Occupied) && !empty.Moments!.Any(m => m.Kind == "nightowl"),
            "Unstaffed club, lights or stage");
        town.Configure("people", 300);
        var full = town.Advance(0);
        InRoom(full, "tavern", 12);
        Check(full.Moments!.Single(m => m.Kind == "nightowl").Id == show.Id, "Population change repeated announcement");
        InRoom(Clock(1.75), "tavern", 6);
        var closed = Clock(2);
        InRoom(closed, "tavern", 0);
        Check(!closed.Moments!.Any(m => m.Kind == "nightowl"), "Closed Night Owl in bulletin");
        var dawn = Clock(5);
        InRoom(dawn, "press", 5);
        Check(dawn.Moments!.Any(m => m.Kind == "edition") && dawn.Apartments!.Any(r => r.Lit), "Morning shift missing");
        InRoom(Clock(9), "press", 3);
        Clock(0);
        var afternoon = Clock(15.5);
        Check(afternoon.Apartments!.Count(r => r.Occupied) < 60, "Stale residents after skipped morning");
        town.Configure("paused", false);
        var resumed = town.Advance(.25);
        var crowd = resumed.Neighbors.Where(n => n.Active && !n.Inside).GroupBy(n => (Math.Round(n.X), Math.Round(n.Z))).Max(g => g.Count());
        Check(crowd < 9, $"A crowd of {crowd} emerged at once after a skipped morning");
    }

    private static void VisitAndRemember()
    {
        var town = Town();
        town.Configure("time", 0);
        town.Configure("weather", "rain");
        var s = town.Advance(.25);
        var club = InRoom(s, "tavern", 12);
        var diner = club.First(n => n.Interaction?.Kind == "supper");
        var pianist = club.Single(n => n.Interaction?.Kind == "piano").Id;
        Check(s.Strays!.All(a => a.Action is "nap" or "groom" or "sit" && a.Z == 78.92), "Animals left the shed in rain");
        town.Configure("clearWeather", true);
        for (var i = 0; i < 10; i++) s = town.Advance(.25);
        var note = town.Inspect($"person-{diner.Id}", false)!.RecentMemories!.Single(m => m.Contains("late supper"));
        var restored = Town();
        restored.ImportMemory(town.ExportMemory());
        var reloaded = restored.Advance(0);
        Check(reloaded.Time == 0 && reloaded.Elapsed == s.Elapsed && reloaded.Apartments!.Count(a => a.Sleeping) > 100 &&
            reloaded.Moments!.Any(m => m.Kind == "nightowl"), "A saved midnight reopened in the afternoon");
        Check(restored.Inspect($"person-{diner.Id}", false)!.RecentMemories!.Contains(note), "Lost a memory on reload");
        var visitors = new HashSet<int>();
        var ids = new HashSet<string>();
        for (var i = 0; i < 270; i++)
        {
            s = town.Advance(.25);
            var guests = InRoom(s, "tavern");
            Check(guests.Any(n => n.Id == pianist && n.Interaction?.Kind == "piano"), "Pianist left a held show");
            foreach (var n in guests) visitors.Add(n.Id);
            ids.Add(s.Moments!.Single(m => m.Kind == "nightowl").Id);
        }
        Check(ids.Count == 1 && visitors.Count > 12, "Expected a single show with changing customers");

        town.Configure("time", 3);
        town.Configure("traffic", 0);
        town.Configure("eventFrequency", 4);
        for (int i = 0; i < 195; i++)
        {
            s = town.Advance(.25);
            Check(!s.Moments!.Any(m => m.Kind is "gathering" or "breakdown" or "emergency"), "False after-hours call");
        }
        Check(s.Apartments!.Count(a => a.Sleeping) > 245, "Too many people awake at three");
        Console.WriteLine($"One show, {visitors.Count} distinct customers and a saved memory. {note}");
    }

    private static void BoxOffice()
    {
        var town = Town();
        town.Configure("time", 19.5);
        var admitted = new HashSet<int>();
        var entered = new HashSet<int>();
        var ids = new HashSet<string>();
        for (int i = 0; i < 155; i++)
        {
            var s = town.Advance(.25);
            var guest = s.Neighbors.SingleOrDefault(n => n.Interaction?.Kind == "ticket");
            var staff = s.Neighbors.SingleOrDefault(n => n.Interaction?.Kind == "usher");
            Check((guest == null) == (staff == null), "One-sided ticket handoff");
            if (guest != null)
            {
                Check(Math.Abs(staff!.Interaction!.Progress - guest.Interaction!.Progress) < .0001 &&
                    Math.Abs(guest.X - staff.X - 1.04) < .08 && Math.Abs(guest.Z - staff.Z) < .08,
                    "Misaligned ticket handoff");
                admitted.Add(guest.Id);
            }
            foreach (var n in s.Neighbors.Where(n => n.Activity == "moviegoer" && n.Inside)) entered.Add(n.Id);
            foreach (var m in s.Moments!.Where(m => m.Kind == "bijou")) ids.Add(m.Id);
        }
        Check(admitted.Count >= 4 && admitted.SetEquals(entered) && ids.Count == 1, "Broken ticket line or duplicate admission event");
    }

    private static void PausedStaffing()
    {
        var cinema = Town(0);
        cinema.Configure("traffic", 0);
        cinema.Configure("paused", true);
        cinema.Configure("time", 19.5);
        Check(!cinema.Advance(0).Moments!.Any(m => m.Kind == "bijou"), "Empty cinema advertised a ticket line");
        cinema.Configure("people", 300);
        var tickets = cinema.Advance(0);
        var show = tickets.Moments!.Single(m => m.Kind == "bijou");
        Check(tickets.Neighbors.Count(n => n.Active && n.Interaction?.Kind == "usher") == 1 &&
            tickets.Neighbors.Count(n => n.Active && n.Interaction?.Kind == "ticket") == 1,
            "Restored population did not staff the box office");
        cinema.Configure("time", 19.75);
        Check(cinema.Advance(0).Moments!.Single(m => m.Kind == "bijou").Id == show.Id,
            "Scrubbing within the same show announced it twice");

        var mail = Town();
        mail.Configure("traffic", 0);
        mail.Configure("paused", true);
        mail.Configure("dayCycle", true);
        mail.Configure("time", 20.25);
        var early = mail.Advance(0).Neighbors.Single(n => n.Active && n.Activity == "nightpost");
        Check(early.Interaction is null, "The postal carrier skipped the walk before the shift started");
        mail.Configure("time", 0);
        var clerk = mail.Advance(0).Neighbors.Single(n => n.Active && n.Interaction?.Kind == "mailwatch");
        Check(clerk.Id == early.Id, "Clock jump replaced a clerk already on the way to the station");
        mail.Configure("people", 12);
        var reduced = mail.Advance(0);
        var relief = reduced.Neighbors.Single(n => n.Active && n.Interaction?.Kind == "mailwatch");
        Check(relief.Id == 11 && reduced.Elapsed == 0, "A paused overnight shift must retain eligible postal coverage");
    }

    public static void Run()
    {
        NewSeedAfterMidnight();
        CrossingAtBedtime();
        ClockAndPopulation();
        VisitAndRemember();
        Town().CheckNightWalks();
        BoxOffice();
        PausedStaffing();
        Console.WriteLine("After-dark checks passed.");
    }
}
