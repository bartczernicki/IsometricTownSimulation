using IsometricTownSimulation;

public static class ServiceChecks
{
    static void Check(bool ok, string reason) { if (!ok) throw new InvalidOperationException(reason); }
    public static void Run()
    {
        foreach (var seed in new[] { 1946, 2046 })
        {
            var town = new TownSimulation(seed, true);
            town.Configure("eventFrequency", 0);
            town.Configure("time", 15.5);
            var first = town.Advance(0);
            var pumps = first.Layout!.ServiceBays;
            Check(pumps.Length == 2, "The station must have two reserved positions");
            var visits = 0;
            var completed = 0;
            var resumed = 0;
            var serviced = new HashSet<int>();
            var uses = new HashSet<string>();
            var previous = first;
            for (var step = 1; step <= 4500; step++)
            {
                var frame = town.Advance(.1);
                if (frame.Service is { } service)
                {
                    var car = frame.Cars[service.VehicleId];
                    Check(car.Active && car.Kind != "bicycle" && car.Occupants!.Contains(car.OwnerId), "Unoccupied service car");
                    if (service.Phase == "approaching" && previous.Service is null) visits++;
                    if (service.Phase == "filling")
                    {
                        var attendant = frame.Neighbors[service.AttendantId];
                        Check(Math.Abs(car.Velocity) < .01 && pumps.Any(b => Math.Abs(b.X - car.X) < .1 && Math.Abs(b.Z - car.Z) < .1),
                            "A moving or misplaced vehicle received fuel");
                        Check(attendant.State == "Pumping gasoline" && Math.Abs(attendant.X - service.PumpX) < 1.1,
                            $"The gasoline nozzle must have an attendant: {attendant.State}");
                        if (service.Progress > .98 && serviced.Add(car.Id)) completed++;
                    }
                }
                foreach (var person in frame.Neighbors)
                    if (person.Interaction is { } interaction) uses.Add(interaction.Kind);
                foreach (var car in frame.Cars)
                    if (Math.Abs(car.Velocity) > .1 && serviced.Remove(car.Id)) resumed++;
                previous = frame;
            }
            Console.WriteLine($"Service {seed}: {visits} planned, {completed} complete, {resumed} resumed. Activities: {string.Join(", ", uses)}");
            Check(completed > 0 && resumed == completed, "All served motorists must resume their journey");
            var night = new TownSimulation(seed, true);
            night.Configure("time", 0);
            for (var i = 0; i < 400; i++) Check(night.Advance(.2).Service is null, "Closed station received a booking");
        }
    }
}
