using Americana.Simulation;

internal static class NightChecks
{
    private static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    private static int CountStreets(TownSimulation.Snapshot state) =>
        state.Neighbors.Count(n => n.Active && !n.Inside);

    private static void Report(TownSimulation.Snapshot s)
    {
        Console.WriteLine($"{s.Time,5:F1}h  street {CountStreets(s),3}  in cars {s.Neighbors.Count(n => n.Active && n.VehicleId.HasValue),2}  lit {s.Apartments!.Count(a => a.Lit),3}  asleep {s.Apartments!.Count(a => a.Sleeping),3}  balcony {s.Neighbors.Count(n => n.Interaction?.Kind == "balcony"),2}  inside club {s.Neighbors.Count(n => n.Activity == "tavern" && n.Interaction != null),2}  press {s.Neighbors.Count(n => n.Activity == "press" && n.Interaction != null)}");
    }

    private static void CheckRooms(TownSimulation.Snapshot s)
    {
        var rooms = s.Apartments!;
        Check(rooms.Length == 300 && rooms.DistinctBy(a => (a.PlaceId, a.Unit)).Count() == 300,
            "Expected an individual room for each potential resident.");
        foreach (var room in rooms)
        {
            var r = s.Neighbors[room.ResidentId];
            Check(room.Occupied == (room.Lit || room.Sleeping) && !(room.Lit && room.Sleeping),
                "Exactly the awake residents should leave a light on at home.");
            if (room.Occupied) Check(r.Active && r.Inside && r.VehicleId == null, "Phantom home occupant.");
        }
        var balconies = new HashSet<string>();
        foreach (var r in s.Neighbors.Where(n => n.Active && n.Interaction?.Kind == "balcony"))
        {
            var unit = rooms[r.Id];
            Check(s.Time >= 17 && s.Time < 23 && s.Weather != "rain" && unit.Lit &&
                r.Interaction!.Id.StartsWith(unit.PlaceId + "/") && balconies.Add(r.Interaction.Id),
                "Unlit, duplicated or unavailable balcony.");
        }
    }

    public static void Run()
    {
        var town = new TownSimulation(1946, true);
        town.Configure("eventFrequency", 0);
        town.Configure("speed", 4);
        town.Configure("people", 300);
        town.Configure("traffic", 80);

        TownSimulation.Snapshot Watch(double h, int duration = 18)
        {
            town.Configure("time", h);
            var s = town.Advance(.25);
            for (int i = 1; i < duration; i++) { CheckRooms(s); s = town.Advance(.25); }
            CheckRooms(s);
            Report(s);
            return s;
        }

        var day = Watch(15.5);
        Watch(18);
        var dusk = Watch(20);
        town.Configure("weather", "rain");
        var rain = Watch(20, 2);
        town.Configure("weather", "clear");
        Watch(22);
        Watch(23);
        var midnight = Watch(0);
        Watch(1);
        var night = Watch(3);
        Watch(5);
        Watch(7);
        Watch(9);
        town.Configure("dayCycle", true);
        for (int i = 0; i < 24 / TownSimulation.TownHoursPerSecond; i++)
        {
            var s = town.Advance(.25);
            CheckRooms(s);
            if (s.Time % 1 == 0) Report(s);
        }
        Check(CountStreets(day) > CountStreets(midnight) && CountStreets(night) < 35, "Overnight street crowd.");
        Check(dusk.Neighbors.Any(p => p.Interaction?.Kind == "balcony"), "No balcony visits.");
        Check(!rain.Neighbors.Any(p => p.Interaction?.Kind == "balcony"), "Balcony in rain.");
        Check(night.Apartments!.Count(a => a.Sleeping) > 245, "Few residents went to bed.");
        Console.WriteLine("Night checks passed.");
    }
}
