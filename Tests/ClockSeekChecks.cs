using System.Diagnostics;
using IsometricTownSimulation.Employment;
using IsometricTownSimulation.Snapshots;
using IsometricTownSimulation.Transportation.Commuting;

namespace IsometricTownSimulation;

public sealed partial class TownSimulation
{
    internal static void CheckClockSeeks()
    {
        var drag = CreateGame(1946);
        drag.Configure("paused", true);
        for (int tick = 50; tick <= 120; tick++)
        {
            drag.Configure("time", tick / 10d);
            drag.Advance(0);
        }
        var workers = drag.cars.Take(drag.traffic).Select(c => c.OwnerId)
            .Where(id => drag.Homes.Households[id].Commute?.Phase == CommutePhase.Working).ToArray();
        if (workers.Length < 8) throw new InvalidOperationException("Morning clock drag missed the work shifts.");
        foreach (var id in workers)
        {
            var history = drag.Brain.GetDecisionHistory(id);
            if (history.Count(d => d.Trigger.Rule == "Work attendance") != 1 ||
                history.Count(d => d.Trigger.Rule == "Work commute") != 1)
                throw new InvalidOperationException($"Morning drag duplicated the commute or lost the attendance draw for {id}.");
        }
        foreach (var shift in TownStaff.Roster.Values.Where(shift => shift.Active(12, false)))
            if (drag.Brain.GetDecisionHistory(shift.Id).Count(d => d.Trigger.Rule == "Staff shift") != 1)
                throw new InvalidOperationException($"Morning drag repeated the staff shift for {shift.Id}.");
        drag.Configure("time", 9.5);
        if (drag.Advance(0).Neighbors[TownStaff.Carrier] is not { Inside: true, Activity: "daypost" } ||
            drag.Schedule.Duties[TownStaff.Carrier].Pose != "sorting")
            throw new InvalidOperationException("The carrier did not return to the sorting desk before the mail route.");
        drag.Configure("time", 7.1);
        drag.Advance(0);
        var leaving = workers.Where(id => drag.Homes.Households[id].Commute?.Phase == CommutePhase.Outbound).ToArray();
        if (leaving.Length == 0 || leaving.Any(id => drag.neighbors[id].Node != drag.Homes.Households[id].Door))
            throw new InvalidOperationException("Rewinding placed an outbound commuter at their workplace.");
        drag.Configure("time", 12);
        drag.Advance(0);
        drag.Configure("time", 16);
        drag.Advance(0);
        if (!workers.Any(id => drag.Homes.Households[id].Commute?.Phase == CommutePhase.Returning))
            throw new InvalidOperationException("Jumping to closing time skipped the ride home.");
        foreach (var seed in new[] { 1946, 2046 })
        {
            var town = CreateGame(seed);
            if (seed == 2046)
            {
                town.Configure("people", 300);
                town.Configure("traffic", 80);
            }
            town.Configure("eventFrequency", 0);
            town.ExerciseClockSlider();
        }
    }

    private void ExerciseClockSlider()
    {
        void Check(bool valid, string reason)
        {
            if (!valid) throw new InvalidOperationException($"Clock {hour:F2} at {elapsed:F2}s: {reason}");
        }

        var owners = cars.Select(c => c.OwnerId).ToArray();
        var count = traffic;
        var watch = new Stopwatch();
        var seeks = 0;
        int Working() => cars.Take(traffic).Count(c =>
            Homes.Households[c.OwnerId].Commute?.Phase == CommutePhase.Working);

        void Verify(Snapshot s)
        {
            Check(s.Cars.Count(c => c.Active) == traffic, $"Lost local vehicles {string.Join(", ", cars.Take(traffic).Where(c => c.Pending).Select(c => c.Id))}");
            Check(s.Neighbors.Count(n => n.Active) == population, "Lost a resident");
            SocietyChecks.VerifyFootprints(s);
            CheckVisitorClearance();
            foreach (var c in cars.Take(traffic))
            {
                Check(c.OwnerId == owners[c.Id], $"Changed vehicle {c.Id}'s owner");
                foreach (var id in c.Occupants)
                    Check(neighbors[id].VehicleId == c.Id && neighbors[id].Position.Distance(c.Position) < .01,
                        $"Detached occupant {id} from {c.Id}");
                if (c.CurrentBay >= 0) Check(Parking.Bays[c.CurrentBay].CarId == c.Id, $"Lost bay for {c.Id}");
                if (Homes.Households[c.OwnerId].Commute is not { Phase: CommutePhase.Working } trip) continue;
                var n = neighbors[c.OwnerId];
                Check(n.VisitStage == "inside" && n.Node == trip.Workplace && !n.VehicleId.HasValue,
                    $"Working commuter {n.Id} is outside their workplace");
                Check(c.Parking && !c.Trip && c.Occupants.Count == 0 && c.CurrentBay >= 0 &&
                    (trip.WorkBay < 0 || c.CurrentBay == trip.WorkBay), $"Missing return parking for {n.Id}");
            }
            foreach (var n in neighbors.Take(population))
                if (n.VehicleId is int id) Check(id < traffic && cars[id].Occupants.Contains(n.Id), $"Stranded rider {n.Id}");
            foreach (var b in Parking.Bays.Where(b => b.CarId >= 0))
                Check(b.CarId < traffic && (cars[b.CarId].CurrentBay == b.Id || cars[b.CarId].TargetBay == b.Id),
                    $"Stale booking at bay {b.Id}");
        }

        Snapshot Seek(double target, double step = 0)
        {
            var start = elapsed;
            var moving = cars.Where(c => c.Trip).Select(c => (c.Id, c.Position)).ToArray();
            var crossing = neighbors.Where(n => n.Crossing).Select(n => (n.Id, n.Position)).ToArray();
            watch.Start();
            Configure("time", target);
            var s = Advance(step);
            watch.Stop();
            seeks++;
            Verify(s);
            if (paused || step == 0)
            {
                Check(elapsed == start && s.Time == target, "Clock edit spent simulation time");
                Check(moving.All(c => cars[c.Id].Position == c.Position), "Live vehicle trip teleported");
                Check(crossing.All(n => neighbors[n.Id].Position == n.Position), "Interrupted a live crossing");
            }
            if (target == 12 && traffic > 0)
            {
                Check(Working() >= 8, $"Only {Working()} commuters at work");
                Check(s.Visitors!.Any(v => v.Kind == "sedan" && v.Velocity > 0), "No midday through traffic");
                Check(s.Visitors!.All(v => v.Kind != "delivery"), "Stale delivery at noon");
            }
            return s;
        }

        for (var i = 0; i < 40; i++) Advance(.25);
        Check(cars.Any(c => c.Trip), "Fixture needs a commute in progress");
        Seek(5);
        for (var i = 0; i < 40; i++) Advance(.25);
        Seek(12, .05);
        var running = Working();
        for (var i = 0; i < 40; i++) Advance(.25);
        Configure("paused", true);
        var dawn = Seek(5, .25);
        Check(Working() == 0 && dawn.Apartments!.Count(a => a.Occupied) > population / 2, "Stale noon shifts before sunrise");
        var noon = Seek(12);
        var car = Visitors.ActiveVisitors().First();
        var pose = car.Position;
        Advance(.25);
        Check(car.Position == pose && elapsed == noon.Elapsed, "Paused traffic moved");
        Check(noon.Cars.Count(c => c.Active && c.Revision != dawn.Cars[c.Id].Revision) >= 4,
            "Work parking did not change between dawn and noon");

        Configure("dayCycle", false);
        foreach (var target in new[] { 23, 0, 5, 7.5, 9, 12.5, 16, 19, 5, 12 }) Seek(target);
        var held = Working();
        Configure("paused", false);
        for (var i = 0; i < 120; i++)
        {
            var s = Advance(.25);
            if (i % 10 == 0) Verify(s);
        }
        Check(hour == 12 && car.Position != pose, "Held time froze traffic");
        Configure("traffic", 0);
        Seek(5);
        Check(Seek(12).Visitors!.Length == 0, "Clock edit ignored traffic off");
        Configure("traffic", count);
        Configure("dayCycle", true);
        Seek(5);
        Seek(12);
        Console.WriteLine($"PASS · {traffic} vehicles, {running} running / {held} held workers at noon, " +
            $"{seeks} forward and reverse edits in {watch.Elapsed.TotalMilliseconds / seeks:F2} ms/edit");
    }
}
