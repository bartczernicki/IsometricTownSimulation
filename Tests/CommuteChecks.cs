using IsometricTownSimulation.Animals;
using IsometricTownSimulation.Employment;
using IsometricTownSimulation.Housing;
using IsometricTownSimulation.Transportation.Commuting;

namespace IsometricTownSimulation;

public sealed partial class TownSimulation
{
    internal void CheckMorningStart()
    {
        var start = Advance(0);
        if (start.Weather != "windy") throw new InvalidOperationException("A fresh town should open in windy weather.");
        var waking = Homes.Households.Take(population).Count(home => home.Phase == HomePhase.Waking);
        var lit = start.Apartments!.Count(room => room.Lit);
        Console.WriteLine($"Opening at {start.Time:F2} with {waking} waking, {lit} lights on, {start.Apartments!.Count(a => a.Sleeping)} asleep.");
        if (start.Time != 6 || !dayCycle || start.Paused || start.Speed != 1 || start.Elapsed != 0)
            throw new InvalidOperationException("A fresh town must open at 6 AM and advance immediately at 1x.");
        if (Homes.Households[TownStaff.Publican].Phase != HomePhase.Asleep)
            throw new InvalidOperationException("The late-shift owner should still be asleep at 6 AM.");
        if (start.Visitors?.Any(v => v.Site == "market" && v.Velocity > 0) != true)
            throw new InvalidOperationException("Expected a morning supplier entering through the tunnel at startup.");
        var delivered = new HashSet<string>();
        var morning = new HashSet<int>();
        var fromHome = new HashSet<int>();
        var walkedDog = false;
        int peak = 0;
        for (var tick = 1; tick <= 4 * 60 * 4; tick++)
        {
            var frame = Advance(.25);
            walkedDog |= frame.Pepper is not null && frame.Neighbors[Pepper.DogOwner].Walking;
            foreach (var v in frame.Visitors!)
                if (v.Site is "diner" or "market" && v.Driver is { Action: "Handoff" } && v.Cargo == 1)
                    delivered.Add(v.Site);
            var moving = 0;
            foreach (var car in cars.Take(traffic))
            {
                var owner = car.OwnerId;
                if (Homes.Households[owner].Commute?.Phase != CommutePhase.Outbound) continue;
                if (neighbors[owner].Node == Homes.Households[owner].Door && start.Apartments![owner].Occupied)
                    fromHome.Add(car.Id);
                if (car.Velocity <= .2 || !car.Occupants.Contains(owner)) continue;
                moving++;
                morning.Add(car.Id);
            }
            peak = Math.Max(peak, moving);
            if (tick == 300 && (!morning.Any(id => cars[id].Kind == "sedan") ||
                !morning.Any(id => cars[id].Kind == "bicycle")))
                throw new InvalidOperationException("Expected drivers and cyclists on the road by 7:15 AM.");
            if (tick == 480 && frame.Apartments!.Count(a => a.Occupied) >= population / 2)
                throw new InvalidOperationException("Most households should have left by 8 AM.");
        }
        if (!walkedDog) throw new InvalidOperationException("Pepper missed the morning walk.");
        if (!delivered.SetEquals(["diner", "market"])) throw new InvalidOperationException("Missing a morning handoff.");
        var drivers = morning.Count(id => cars[id].Kind == "sedan");
        var cyclists = morning.Count(id => cars[id].Kind == "bicycle");
        var departures = morning.Intersect(fromHome).Count();
        Console.WriteLine($"By 10 AM · {drivers} drivers, {cyclists} cyclists, {peak} moving together, {departures} started inside their homes.");
        if (waking <= population / 2 || lit < waking || Math.Abs(hour - 10) > 1e-8 ||
            drivers < 16 || cyclists < 4 || peak < 4 || departures < 16)
            throw new InvalidOperationException("Expected most neighbors waking up, followed by the morning rush from home.");
    }

    internal void CheckCommutes()
    {
        static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        Configure("dayCycle", true);
        Configure("speed", 4);
        Configure("eventFrequency", 0);
        // Start in the afternoon, park after work and wake up the next morning.
        for (var i = 0; i < 12 / TownHoursPerSecond; i++) Advance(.25);
        Check(hour is >= 3 and < 4, "The day must wrap from afternoon to the following morning");
        HashSet<int> morning = [], atWork = [], returning = [], arrived = [], finished = [];
        var concurrent = 0;
        var held = false;
        for (var i = 0; i < 20 / TownHoursPerSecond / FixedStep && hour < 23; i++)
        {
            // At 4× a whole second passes per sample. An early returner can
            // finish the trip and leave again before the next sample. Observe
            // each fixed step at the door to verify the actual arrival.
            var atDoor = cars.Take(traffic).Any(c => Homes.Households[c.OwnerId].Commute?.Phase == CommutePhase.Returning &&
                neighbors[c.OwnerId].VisitStage is "entering" or "inside");
            Advance(atDoor ? FixedStep / speed : .25);
            var moving = 0;
            foreach (var car in cars.Take(traffic))
            {
                var n = neighbors[car.OwnerId];
                if (Homes.Households[n.Id].Commute is not { } trip) continue;
                var riding = n.VehicleId == car.Id && car.Occupants.Contains(n.Id) && car.Velocity > .2;
                if (riding && trip.Phase == CommutePhase.Outbound && hour is >= 5 and <= 10)
                {
                    moving++;
                    morning.Add(car.Id);
                }
                if (!morning.Contains(car.Id)) continue;
                if (trip.Phase == CommutePhase.Working)
                {
                    Check(n.VisitStage == "inside" && n.Node == trip.Workplace && n.VehicleId is null,
                        $"Worker {n.Id} must reach their real workplace on foot");
                    Check(!car.Trip && car.CurrentBay == trip.WorkBay && car.CurrentBay != trip.HomeBay &&
                        Parking.Bays[car.CurrentBay].CarId == car.Id && car.Occupants.Count == 0,
                        $"Vehicle {car.Id} must stay parked at work throughout the shift");
                    atWork.Add(car.Id);
                }
                if (riding && trip.Phase == CommutePhase.Returning && atWork.Contains(car.Id)) returning.Add(car.Id);
                if (returning.Contains(car.Id) &&
                    n.Node == Homes.Households[n.Id].Door && n.VisitStage == "inside" && n.VehicleId is null &&
                    car.CurrentBay >= 0 && car.CurrentBay != trip.WorkBay) arrived.Add(car.Id);
                if (trip.Phase == CommutePhase.Finished && arrived.Contains(car.Id)) finished.Add(car.Id);
            }
            concurrent = Math.Max(concurrent, moving);
            if (!held && hour > 12)
            {
                held = true;
                Configure("dayCycle", false);
                for (var second = 0; second < 10; second++) Advance(.25);
                Configure("dayCycle", true);
            }
        }

        int Bikes(HashSet<int> ids) => ids.Count(id => cars[id].Kind == "bicycle");
        int Motors(HashSet<int> ids) => ids.Count(id => cars[id].Kind == "sedan");
        Console.WriteLine($"Morning {Motors(morning)} drivers, {Bikes(morning)} cyclists, {concurrent} moving together. " +
            $"Parked {atWork.Count}, retrieved {returning.Count}, home {Motors(finished)} drivers and {Bikes(finished)} cyclists.");
        Check(Motors(morning) >= 16 && Bikes(morning) >= 4 && concurrent >= 4, "Morning rush missing");
        Check(Motors(finished) >= 16 && Bikes(finished) >= 4, "Too few workers used their own vehicles both ways");
        new TownSimulation(1946, true).CheckAfternoonStart();
    }

    private void CheckAfternoonStart()
    {
        Configure("dayCycle", true);
        Configure("eventFrequency", 0);
        Advance(.05);
        var workers = cars.Take(traffic).Where(c => Homes.Households[c.OwnerId].Commute?.Phase == CommutePhase.Working).ToArray();
        if (workers.Length < 4 || workers.Any(c => c.CurrentBay < 0 || c.Occupants.Count != 0 ||
            neighbors[c.OwnerId].VisitStage != "inside" || Parking.Bays[c.CurrentBay].CarId != c.Id))
            throw new InvalidOperationException("A moving afternoon needs parked workers ready to head home");
        Configure("speed", 4);
        for (var i = 0; i < 3 / TownHoursPerSecond && hour < 18; i++)
        {
            Advance(.25);
            var rider = workers.FirstOrDefault(c => c.Velocity > .2 && c.Occupants.Contains(c.OwnerId) &&
                Homes.Households[c.OwnerId].Commute?.Phase == CommutePhase.Returning);
            if (rider is null) continue;
            Configure("traffic", 0);
            Advance(.25);
            if (neighbors[rider.OwnerId].VehicleId.HasValue || Parking.Bays.Any(b => b.CarId == rider.Id) ||
                Homes.Households[rider.OwnerId].Commute!.Intent is not null)
                throw new InvalidOperationException("Interrupted commuters must release both spaces and resume on foot");
            return;
        }
        throw new InvalidOperationException("An afternoon start should show workers retrieving parked vehicles");
    }
}
