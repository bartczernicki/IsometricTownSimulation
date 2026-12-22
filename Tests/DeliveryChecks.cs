using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Residents;
using IsometricTownSimulation.Transportation.Vehicles;

namespace IsometricTownSimulation;

public sealed partial class TownSimulation
{
    internal void CheckDeliveries(HashSet<int> sizes)
    {
        Configure("eventFrequency", 0);
        Configure("speed", 4);
        foreach (var start in new[] { 4.25, 15.0 })
        {
            Configure("time", start);
            var expected = Scheduled.Deliveries.Drops.Where(d => d.Shift.Start == Math.Ceiling(start + .01)).ToArray();
            var handoffs = new Dictionary<string, HashSet<int>>();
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
                        if (d.Total > 0 && handoffs.GetValueOrDefault(d.Site)?.Count == d.Total) exits.Add(d.Site);
                        continue;
                    }
                    if (truck.Driver is not { } driver) continue;
                    if (arrivals.Add(d.Site))
                    {
                        Console.WriteLine($"{d.Site} arrival {frame.Time:F3} with {truck.TotalCargo} crate(s)");
                        sizes.Add(truck.TotalCargo);
                        handoffs.Add(d.Site, []);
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
                    if (truck.Velocity != 0 || Society.PointInsideVehicle(new(driver.X, driver.Z), new(truck.X, truck.Z), truck.Yaw, truck.Kind))
                        throw new Exception("Driver inside a moving or parked truck");
                    if (driver.Action == "Handoff" && driver.Progress > .4)
                    {
                        if (driver.Reception < 1 || new Point(driver.X, driver.Z).Distance(d.Door) > 1.1)
                            throw new Exception("Missing physical handoff");
                        if (truck.TotalCargo is < 1 or > 4 || truck.TotalCargo != d.Total) throw new Exception("Bad manifest");
                        if (truck.Cargo <= 0 || truck.Cargo > truck.TotalCargo) throw new Exception("Handoff without a crate");
                        handoffs[d.Site].Add(truck.Cargo);
                    }
                }
                if (exits.Count == expected.Length) break;
            }
            foreach (var d in expected)
                if (!exits.Contains(d.Site) || d.Cargo != 0 || Visitors.DeliveryTruck(d.Site) != null)
                    throw new Exception($"{d.Site}: {d.Stage}, {d.Cargo} left, {Visitors.DeliveryTruck(d.Site)?.Status}");
        }
        Configure("dayCycle", false);
        Configure("time", 5);
        var runs = Visitors.Vehicles.Select(c => c.Revision).ToArray();
        for (int i = 0; i < 170; i++) Advance(.25);
        foreach (var truck in Visitors.Vehicles.Where(v => Visitors.DeliverySite(v.Id) is "diner" or "market"))
            if (truck.Revision != runs[truck.Id - Visitors.FirstVisitor] + 1) throw new Exception("Held time repeated or missed delivery");
        Configure("traffic", 0);
        if (Advance(.1).Visitors!.Length != 0) throw new Exception("Visitor left in empty town");
        Console.WriteLine("PASS · three deliveries, one handoff per crate, owner schedules, departures, pause and clock hold");
    }
}
