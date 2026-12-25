using System.Text.Json.Nodes;
using IsometricTownSimulation;
using IsometricTownSimulation.Employment;
using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Layouts;
using IsometricTownSimulation.Venues;

public static class ActivityChecks
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    public static void Run()
    {
        PostedHours();
        Reservations();
        LandmarkVisits();
        MealAndReading();
        PausedPatio();
        AdultResponders();
        PairRounds();
        VisitLiveMoments();
        PhysicalVisits();
    }

    private static void PostedHours()
    {
        var town = new TownSimulation(1946, true);
        town.Configure("paused", true);
        PlaceHours Site(string id, double time)
        {
            town.Configure("time", time);
            return town.Advance(0).Places!.Single(p => p.Id == id);
        }
        Check(Site("school", 8).Open && !Site("school", 16).Open, "School is open from 08 to 16");
        Check(Site("hall", 8).Open && !Site("hall", 20).Open, "Playground is open from 08 to 20");
        Check(Site("cafe", 7).Open && !Site("cafe", 22).Open, "Patio is open from 07 to 22");
        Check(Site("gas", 6).Open && !Site("gas", 22).Open, "Service station is open from 06 to 22");
        Check(Site("station", 0).Open && Site("station", 23.99).Open, "Station remains open overnight");
        town.Configure("weather", "rain");
        Check(!Site("cafe", 12).Open && !Site("hall", 12).Open && Site("diner", 12).Open,
            "Weather immediately changes outdoor hours even while paused");
        Check(Site("cafe", 12).PlaceId == Site("diner", 12).PlaceId, "The patio shares the diner's building");
    }

    private static IntelligenceWorld NewWorld(int count)
    {
        var brain = new IntelligenceWorld(1946, count, 0, expanded: true);
        brain.Configure("eventFrequency", 0);
        brain.Configure("sociability", 0);
        return brain;
    }

    private static AgentObservation At(int id, double x, double z, bool inside = false) =>
        new(id, x, z, true, false, inside, null, "standing");

    private static void LandmarkVisits()
    {
        var world = NewWorld(12);
        var people = Enumerable.Range(0, 12).Select(i => At(i, 0, 0)).ToArray();
        world.Step(0, 0, 12, "clear", people.Length, people, []);
        foreach (var site in new[] { "memorial", "fountain", "gazebo", "clock", "newsstand" })
        {
            var capacity = world.Site(site).Capacity;
            var visitors = new List<Point>();
            for (var i = 0; i < capacity; i++)
            {
                Check(world.RequestActivity(i, site, true), $"Visitor {i} could not reserve {site}");
                if (world.ReservedSlot(i) is not { Viewing: true } spot)
                    throw new InvalidOperationException($"Visitor {i} has no standing room at {site}");
                var mark = new Point(spot.X, spot.Z);
                Check(visitors.All(p => p.Distance(mark) >= 2 * SceneGeometry.WalkingRadius), $"Two visitors overlap at {site}");
                visitors.Add(mark);
            }
        }
    }

    private static void Reservations()
    {
        var world = NewWorld(12);
        var people = Enumerable.Range(0, 12).Select(i => At(i, 0, 0)).ToArray();
        world.Step(0, 0, 16, "clear", 12, people, []);
        foreach (var p in people) world.NotifyInterrupted(p.Id, "Clearing test setup");
        Check(!world.RequestActivity(1, "play", true), "Adults meet at the gate without occupying children's equipment");
        int[] children = [0, 7, 8, 9];
        foreach (var id in children)
            Check(world.RequestActivity(id, "play", true), "Play equipment is available to children");
        Check(children.Select(i => world.ReservedSlot(i)!.Id).ToHashSet().SetEquals(["swing", "slide", "sandbox-0", "sandbox-1"]),
            "Four children get four different play slots");
        int[] customers = [1, 3, 4, 5, 6, 10];
        foreach (var id in customers)
            Check(world.RequestActivity(id, "cafe", true), "Six patio reservations");
        Check(customers.Select(i => world.ReservedSlot(i)!.Id).Distinct().Count() == 6 && !world.RequestActivity(11, "cafe", true),
            "Each seat has exactly one owner");
        world.NotifyInterrupted(4, "Changed plans");
        Check(world.RequestActivity(11, "cafe", true), "Interruption frees the seat");
        var saved = world.ExportMemory();
        world.ImportMemory(saved);
        Check(people.All(p => world.ReservedSlot(p.Id) is null), "Reload never restores stale physical slots");
        world.Step(.05, .05, 16, "clear", 12, people, []);
        Check(world.Affordances.Single(a => a.Id == "cafe").Reservations.Count == 6 &&
            people.All(p => world.ActiveSlot(p.Id) is null), "Reacquiring a destination does not simulate arrival");
        world.NotifyEvent("rain", "Passing rain", 0, 0, 30);
        world.Step(.05, .1, 16, "clear", 12, people, []);
        Check(world.Affordances.Where(a => a.Id is "cafe" or "play" or "hall").All(a => !a.Available && a.Reservations.Count == 0),
            "Autonomous rain closes outdoor visits and releases reservations");
        Check(world.GetIntent(1).AffordanceId == "diner" && world.GetIntent(7).AffordanceId == "library",
            "Visitors seek indoor alternatives when rain starts");
    }

    private static void AdultResponders()
    {
        var world = NewWorld(2);
        AgentObservation[] witnesses = [At(0, 5, 4), At(1, 5, 4)];
        world.Step(0, 0, 12, "clear", 2, witnesses, []);
        var incident = world.NotifyEvent("breakdown", "A stalled motor", 5, 4, 180);
        world.Step(2, 2, 12, "clear", 2, witnesses, []);
        var job = "respond-" + incident.Id;
        Check(!world.RequestActivity(0, job, true) && world.RequestActivity(1, job, true),
            "Only the adult witness should be able to take a repair errand");
    }

    private static void PausedPatio()
    {
        var world = NewWorld(1);
        world.Step(0, 0, 12, "clear", 1, [At(0, -9, 36)], []);
        Check(world.RequestActivity(0, "cafe", true), "Reserved outdoor lunch");
        var seat = world.ReservedSlot(0)!;
        for (var i = 1; i <= 3; i++) world.Step(1, i, 12, "clear", 1, [At(0, seat.X, seat.Z)], []);
        Check(world.ActiveSlot(0) is not null, "Sat down outdoors");
        world.SetClockWhilePaused(12, "rain");
        Check(world.ActiveSlot(0) is null && world.CurrentGoal(0) != "cafe" && world.Elapsed == 3,
            "Paused rain left a customer outdoors or advanced time");
    }

    private static void MealAndReading()
    {
        var world = NewWorld(1);
        var memory = JsonNode.Parse(world.ExportMemory())!;
        memory["residents"]![0]!["needs"]!["hunger"] = .8;
        world.ImportMemory(memory.ToJsonString());
        double Hunger() => JsonNode.Parse(world.ExportMemory())!["residents"]![0]!["needs"]!["hunger"]!.GetValue<double>();
        world.Step(0, 0, 12, "clear", 1, [At(0, -9, 36)], []);
        Check(world.RequestActivity(0, "cafe", true), "Hungry visitor reserves a patio seat");
        var seat = world.ReservedSlot(0)!;
        world.Step(1, 1, 12, "clear", 1, [At(0, seat.X, seat.Z + .4)], []);
        Check(world.ActiveSlot(0) is null && Hunger() > .8, "No floating seated pose or meal benefit before arrival");
        var time = 1;
        do
        {
            world.Step(1, ++time, 12, "clear", 1, [At(0, seat.X, seat.Z)], []);
            if (world.ActiveSlot(0) is not null)
                Check(world.GetIntent(0).Gesture == "eating" && Hunger() > .8, "Eating takes time before hunger is reduced");
        } while (world.GetIntent(0).ActionProgress < 1 && time < 120);
        Check(Hunger() < .45 && world.ReservedSlot(0) is null, "Finishing a meal reduces hunger and frees the seat");
        foreach (var (site, item, gesture) in new[] { ("library", "book", "reading"), ("market", "shopping-bag", "eating"), ("newsstand", "newspaper", "reading") })
        {
            Check(world.RequestActivity(0, site, true), "Start a purchase or loan");
            var door = world.Affordances.Single(a => a.Id == site);
            var counter = world.ReservedSlot(0);
            for (var i = 0; i < 120 && world.GetIntent(0).ActionProgress < 1; i++)
                world.Step(1, ++time, 12, "clear", 1, [At(0, counter?.X ?? door.X, counter?.Z ?? door.Z, door.Indoor)], []);
            Check(world.GetIntent(0).CarriedItem == item, "Acquire the actual item at the shop");
            Check(world.RequestActivity(0, "bench-0", true), "Reserve a park seat");
            var bench = world.ReservedSlot(0)!;
            for (var i = 0; i < 2; i++) world.Step(1, ++time, 12, "clear", 1, [At(0, bench.X, bench.Z)], []);
            Check(world.GetIntent(0).Gesture == gesture, "Bench activity matches what the visitor brought");
        }
    }

    private static void PairRounds()
    {
        foreach (var (game, interruption) in new[]
        {
            ("catch", "host"), ("hopscotch", "rain"), ("catch", "population")
        })
        {
            var world = NewWorld(10);
            var people = new[] { At(0, 0, 0), At(1, 0, 0), At(7, 0, 0) };
            world.Step(0, 0, 16, "clear", 10, people, []);
            foreach (var person in people) world.NotifyInterrupted(person.Id, "Test setup");
            Check(!world.RequestActivity(1, game, true), "Adults cannot reserve a child's spot");
            Check(world.RequestActivity(0, game, true) && world.RequestActivity(7, game, true), "Two children reserve the game");
            var a = world.ReservedSlot(0)!;
            var b = world.ReservedSlot(7)!;
            people[0] = At(0, a.X, a.Z);
            for (var i = 1; i <= 4; i++) world.Step(1, i, 16, "clear", 10, people, []);
            Check(world.ActiveSlot(0) is null && world.PlayPartner(0) is null, "No solo game before both arrive");
            people[2] = At(7, b.X, b.Z);
            for (var i = 5; i <= 10; i++) world.Step(1, i, 16, "clear", 10, people, []);
            Check(world.PlayPartner(0) == 7 && world.PlayPartner(7) == 0 &&
                world.GetIntent(0).ActionProgress > 0 && world.GetIntent(0).ActionProgress == world.GetIntent(7).ActionProgress,
                "Reciprocal play with one clock");
            if (interruption == "host") world.NotifyInterrupted(7, "Leaving the lawn");
            else if (interruption == "rain") world.SetClockWhilePaused(16, "rain");
            else world.Step(1, 11, 16, "clear", 7, people, []);
            Check(world.PlayPartner(0) is null && world.PlayPartner(7) is null &&
                world.Affordances.Single(x => x.Id == game).Reservations.Count == 0, "Rain or a departing playmate ends both turns");
            world.Step(1, 12, 0, "clear", 10, people, []);
            Check(world.ActiveSlot(0) is null && world.ActiveSlot(7) is null, "Interrupted players stay off the lawn after close");
            Check(!world.RequestActivity(0, game, true), "The lawn closes overnight");
        }
    }

    private static void VisitLiveMoments()
    {
        var town = new TownSimulation(1946, true);
        town.Configure("weather", "rain");
        var frame = town.Advance(.25);
        var shower = frame.Moments!.Single(m => m.Kind == "rain");
        Check(town.PauseForMoment(shower.Id)?.Title == shower.Title, "Accept a current live event");
        var held = town.Advance(.3);
        Check(held.Paused && held.Elapsed == frame.Elapsed, "Stop the owner before returning a visit");
        town.Configure("clearWeather", true);
        Check(town.Advance(0).Weather == "clear" && town.GetIncidents().Single(i => i.Id == shower.Id).Resolved,
            "Clear a shower without advancing paused time");
        town.Configure("paused", false);
        Check(town.PauseForMoment(shower.Id) is null && !town.Advance(.1).Paused,
            "Expired moment rejected without pausing");
    }

    private static void PhysicalVisits()
    {
        var town = new TownSimulation(1946, true);
        town.Configure("time", 16.25);
        town.Configure("eventFrequency", 0);
        town.Configure("traffic", 0);
        var used = new HashSet<string>();
        var gestures = new HashSet<string>();
        var maxSlideZ = 0d;
        var newspaper = false;
        var gameVisit = false;
        var rooms = town.GetPlaceHours().Where(p => p.Id is "barber" or "pharmacy" or "bakery" or "hardware" or
            "books" or "post" or "police" or "theater" or "diner" or "gas" or "station" or "school" or
            "market" or "library" or "cooperative").Select(p => "room/" + p.PlaceId).ToHashSet();
        var indoorRoles = new HashSet<string>();
        var walkedAisle = false;
        for (var i = 0; i < 900; i++)
        {
            var frame = town.Advance(.3);
            var occupied = new HashSet<string>();
            foreach (var person in frame.Neighbors)
            {
                if (person.Interaction is not { } pose) continue;
                // A room contains several real visitors. Its ID identifies
                // the building while an outdoor slot identifies a single seat.
                if (pose.Id.StartsWith("room/", StringComparison.Ordinal))
                {
                    Check(person.Active && person.Inside && person.VehicleId == null && rooms.Contains(pose.Id),
                        $"Indoor visitor {person.Id} must be inside a known room: {pose.Id}");
                    Check((pose.Kind is "visitor" or "worker" || pose.Id == "room/place-6" && pose.Kind == "prisoner") && pose.Progress is >= 0 and <= 1 &&
                        person.X == pose.X && person.Z == pose.Z && person.Yaw == pose.Yaw,
                        "Indoor progress must follow the resident's physical entry point");
                    indoorRoles.Add(pose.Kind);
                    walkedAisle |= pose.Progress is > 0 and < 1;
                    continue;
                }
                Check(occupied.Add(pose.Id), "Physical slot cannot be occupied twice");
                if (pose.Id == "tavern/0")
                {
                    Check(person.Id == TownStaff.Publican && person.Inside && person.VehicleId == null &&
                        pose.Kind == "barsetup" && person.X == pose.X && person.Z == pose.Z && person.Yaw == pose.Yaw &&
                        !frame.Places!.Single(site => site.Id == "tavern").Open,
                        "Only Ott’s Bar owner should be setting up at the counter before opening");
                    continue;
                }
                Check(!person.Inside && !person.Walking && person.X == pose.X && person.Z == pose.Z && person.Yaw == pose.Yaw,
                    $"Pose {pose.Id} must follow stationary visitor {person.Id} at the physical anchor");
                if (pose.Kind == "reading" && person.CarriedItem == "newspaper") newspaper = true;
                if (pose.Kind is "catch" or "hopscotch" or "slide" or "swing" or "sandbox")
                    Check(person.Appearance!.Category == "child", "Only children occupy play equipment");
                if (pose.Kind == "slide") maxSlideZ = Math.Max(maxSlideZ, pose.Z);
                used.Add(pose.Id);
                gestures.Add(pose.Kind);
            }
            foreach (var moment in frame.Moments!.Where(m => m.Kind is "catch" or "hopscotch"))
            {
                Check(moment.Partner.HasValue && moment.Person.HasValue && frame.Moments!.Count(m => m.Kind == moment.Kind) == 1,
                    "A game gets one bubble for both players");
                if (gameVisit) continue;
                var visit = town.PauseForMoment(moment.Id);
                Check(visit != null && visit.X > 7 && visit.Z > 73 && town.Advance(.1).Paused, "Visit both players on the lawn");
                town.Configure("paused", false);
                gameVisit = true;
            }
            Check(frame.Places!.Single(p => p.Id == "cafe").Visitors == occupied.Count(id => id.StartsWith("cafe-")),
                "The patio occupancy excludes reservations still en route");
        }
        Console.WriteLine($"Activities observed: {string.Join(", ", gestures)}. Locations: {string.Join(", ", used.Order())}");
        Check(gameVisit && gestures.Contains("hopscotch") && gestures.Contains("catch"), "Both games start autonomously");
        Check(walkedAisle && indoorRoles.SetEquals(["worker", "visitor"]), "Workers and visitors use the indoor aisles");
        Check(GardenLayout.North.Benches.All(b => used.Any(id => id.StartsWith(b.Id + "-", StringComparison.Ordinal))),
            "Neighbors reach the seats on both sides of the new court garden");
        Check(newspaper, "At least one actual newspaper reader visits a bench");
        Check(maxSlideZ >= 76.25, "A child reaches the foot of the slide");
        Check(gestures.IsSupersetOf(["swing", "sandbox", "waiting", "reading", "eating", "drinking", "sitting", "talking"]),
            "Autonomous residents visibly use the park, patio, playground and station");
    }
}
