namespace Americana.Simulation;

public sealed partial class TownSimulation
{
    internal void CheckDeliveries()
    {
        Configure("eventFrequency", 0);
        Configure("speed", 4);
        foreach (var start in new[] { 4.25, 15.0 })
        {
            Configure("time", start);
            var expected = drops.Where(d => d.Shift.Start == Math.Ceiling(start + .01)).ToArray();
            var handoffs = new Dictionary<string, int>();
            var arrivals = new HashSet<string>();
            var exits = new HashSet<string>();
            bool pausedHere = false;
            for (var tick = 0; tick < 950; tick++)
            {
                var frame = Advance(.05);
                foreach (var d in expected)
                {
                    var truck = frame.Visitors!.FirstOrDefault(v => v.Site == d.Site);
                    if (truck == null)
                    {
                        if (handoffs.GetValueOrDefault(d.Site) == 2) exits.Add(d.Site);
                        continue;
                    }
                    if (truck.Driver is not { } driver) continue;
                    if (arrivals.Add(d.Site))
                    {
                        Console.WriteLine($"{d.Site} arrival {frame.Time:F3}");
                        if (frame.Time < d.Shift.Start || frame.Time >= d.Shift.Start + 1 ||
                            !frame.Neighbors[d.Owner].Inside || frame.Places!.Single(p => p.Id == d.Site).Open)
                            throw new Exception("Delivery missed owner prep");
                        if (!pausedHere)
                        {
                            var item = frame.Moments!.Single(m => m.Kind == d.Kind);
                            if (PauseForMoment(item.Id) == null || Advance(.1).Elapsed != frame.Elapsed)
                                throw new Exception("Missing delivery camera or pause");
                            Configure("paused", false);
                            pausedHere = true;
                        }
                    }
                    if (truck.Velocity != 0 || PointInsideVehicle(new(driver.X, driver.Z), new(truck.X, truck.Z), truck.Yaw, truck.Kind))
                        throw new Exception("Driver inside a moving or parked truck");
                    if (driver.Action == "Handoff" && driver.Progress > .4)
                    {
                        if (driver.Reception < 1 || new Point(driver.X, driver.Z).Distance(d.Door) > 1.1)
                            throw new Exception("Missing physical handoff");
                        handoffs[d.Site] = 3 - truck.Cargo;
                    }
                }
                if (exits.Count == expected.Length) break;
            }
            foreach (var d in expected)
                if (!exits.Contains(d.Site) || d.Cargo != 0 || DeliveryTruck(d.Site) != null)
                    throw new Exception($"{d.Site}: {d.Stage}, {d.Cargo} left, {DeliveryTruck(d.Site)?.Status}");
        }
        Configure("dayCycle", false);
        Configure("time", 5);
        var runs = visitors.Select(c => c.Revision).ToArray();
        for (int i = 0; i < 170; i++) Advance(.25);
        foreach (var truck in visitors.Where(v => DeliverySite(v.Id) is "diner" or "market"))
            if (truck.Revision != runs[truck.Id - FirstVisitor] + 1) throw new Exception("Held time repeated or missed delivery");
        Configure("traffic", 0);
        if (Advance(.1).Visitors!.Length != 0) throw new Exception("Visitor left in empty town");
        Console.WriteLine("PASS · three deliveries, six handoffs, owner schedules, departures, pause and clock hold");
    }
}
