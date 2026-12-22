using IsometricTownSimulation;
using IsometricTownSimulation.Employment;
using IsometricTownSimulation.Residents;
using IsometricTownSimulation.Snapshots;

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

    private static ResidentPose[] InRoom(Snapshot s, string site, int? count = null)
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
        Snapshot Clock(double hour)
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
        InRoom(Clock(1.75), "tavern", 12);
        var closed = Clock(2);
        Check(InRoom(closed, "tavern", 1).Single().Interaction?.Kind == "barclean",
            "Only the owner should stay after closing");
        Check(!closed.Moments!.Any(m => m.Kind == "nightowl"), "Closed Ott’s Bar in bulletin");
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
        Check(note.Contains("Ott’s Bar"), "The bar is missing from the guest's memory");
        var restored = Town();
        var memory = town.ExportMemory().Replace(@"Ott\u2019s Bar", "the Night Owl").Replace("Ott’s Bar", "the Night Owl");
        Check(memory.Contains("the Night Owl"), "No historical venue to migrate");
        restored.ImportMemory(memory);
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

    internal static void Workdays(bool traffic = false)
    {
        var town = Town(48);
        town.Configure("traffic", 0);
        town.Configure("paused", true);
        Snapshot Clock(double h)
        {
            town.Configure("time", h);
            var frame = town.Advance(0);
            Check(frame.Elapsed == 0, "Scrubbing a shift advanced time.");
            return frame;
        }
        foreach (var (id, site, start, prep) in new[]
        {
            (TownStaff.Market, "market", 5, "stocking"), (TownStaff.Diner, "diner", 5, "breakfast"),
            (TownStaff.Hardware, "hardware", 6, "arranging"), (TownStaff.Publican, "tavern", 16, "barsetup")
        })
        {
            var shift = Clock(start);
            var owner = shift.Neighbors[id];
            Check(owner.Inside && owner.Interaction?.Kind == prep && !shift.Apartments![id].Occupied &&
                !shift.Places!.Single(s => s.Id == site).Open && town.Inspect($"person-{id}")!.Occupation.Contains("owner"),
                $"Missing pre-opening shift at {site}: {owner.State}");
            var open = Clock(start + 1);
            Check(open.Places!.Single(s => s.Id == site).Open &&
                open.Neighbors[id].Interaction?.Kind == (site == "tavern" ? "bartender" : "worker"),
                $"Opening lost its owner at {site}.");
        }
        Check(InRoom(Clock(3.49), "tavern", 1).Single().Id == TownStaff.Publican, "Ott’s Bar closed too early.");
        InRoom(Clock(3.5), "tavern", 0);
        town.Configure("people", 16);
        Clock(0);
        town.Configure("people", 48);
        Check(town.Advance(0).Neighbors.Single(n => n.Active && n.Interaction?.Kind == "bartender").Id == TownStaff.Publican,
            "Ott’s Bar counter was double-booked after restoring the owner's household.");
        Check(Clock(9).Apartments![TownStaff.Publican].Sleeping, "The owner did not sleep after closing.");
        Check(Clock(9.5).Neighbors[TownStaff.Carrier].Interaction is { Id: "room/place-5", Kind: "sorting" },
            "The carrier missed the sorting shift.");
        var late = Clock(15.7);
        Check(late.Neighbors[TownStaff.Carrier].State == "Delivering a letter" &&
            town.Inspect("person-11")!.RecentMemories!.All(s => !s.Contains("Delivered mail")),
            "A skipped route must not credit unseen deposits.");
        var day = Town(traffic ? 240 : 48);
        if (!traffic) day.Configure("traffic", 0);
        day.Configure("time", 3.5);
        day.Configure("dayCycle", true);
        var drops = new List<(double X, double Z)>();
        var duties = new HashSet<string>();
        var frame = day.Advance(0);
        while (frame.Time < 20)
        {
            frame = day.Advance(.25);
            foreach (var shift in TownStaff.Roster.Values)
                if (frame.Neighbors[shift.Id].Interaction?.Kind is string pose) duties.Add(pose);
            var alice = frame.Neighbors[TownStaff.Carrier];
            if (frame.Time is >= 16.05 and < 17)
                Check(alice.Activity == "evening", "The carrier did not head directly home at four.");
            if (alice.State == "Delivering a letter")
            {
                Check(frame.Time is >= 10 and < 16 && !alice.Inside, "Delivery outside the daytime route.");
                if (drops.Count == 0 || drops[^1] != (alice.X, alice.Z)) drops.Add((alice.X, alice.Z));
            }
        }
        Check(duties.IsSupersetOf(["stocking", "arranging", "breakfast", "barsetup", "sorting"]),
            $"Missing moving shift: {string.Join(", ", duties)}");
        Check(drops.Count == 9 && drops.Distinct().Count() == 9, $"Wrong residential stops: {string.Join(", ", drops)}");
        Check(frame.Apartments![TownStaff.Carrier].Occupied, "Alice did not come home after the route.");
        Console.WriteLine("Daytime staff, delivery route, opening and closing shifts passed.");
    }

    public static void Run()
    {
        Workdays();
        NewSeedAfterMidnight();
        CrossingAtBedtime();
        ClockAndPopulation();
        VisitAndRemember();
        Town().CheckNightWalks();
        Town(72).CheckLastCall();
        TownSimulation.CheckClosingShortcut();
        BoxOffice();
        PausedStaffing();
        Console.WriteLine("After-dark checks passed.");
    }
}
