using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Residents;
using IsometricTownSimulation.Transportation.Parking;
using IsometricTownSimulation.Transportation.Vehicles;

namespace IsometricTownSimulation;

public sealed partial class TownSimulation
{
    internal static void CheckEngineOrder()
    {
        var town = CreateGame(8008);
        town.Configure("traffic", 0);
        town.Configure("people", 0);
        town.Configure("eventFrequency", 0);
        town.Advance(0);
        var fire = town.Events.Incidents.Fire;
        if (!town.StartApartmentFire("home-4") || fire.Current is not { } scene)
            throw new InvalidOperationException("Could not start the Elm Court dispatch.");
        var lead = fire.Engines[0];
        var ladder = fire.Engines[1];
        var ladderBay = ladder.Position;
        var blocker = town.Visitors.Vehicles[0];
        blocker.Pending = false;
        blocker.Yaw = -Math.PI / 2;
        blocker.Position = new(lead.Position.X, 66 - ParkingManager.LaneOffset);

        void Step()
        {
            town.elapsed += FixedStep;
            town.Society.RebuildSpatialIndex();
            fire.Step();
            if (Society.VehicleFootprintsOverlap(lead.Position, lead.Yaw, ladder.Position, ladder.Yaw, lead.Kind, ladder.Kind))
                throw new InvalidOperationException("Fire engines overlapped.");
            if (scene.ClearAt < 0 && (town.elapsed - scene.Started < 6.6 || lead.Distance < lead.DepartureEnd) &&
                (ladder.Trip || ladder.Status != "Ready" || ladder.Position != ladderBay))
                throw new InvalidOperationException("The ladder left its bay before the first engine merged.");
        }

        // Keep westbound traffic across the first bay beyond both dispatch times.
        while (town.elapsed < 10) Step();
        if (!lead.Trip || lead.Distance != 0 || lead.BlockedBy != blocker.Id)
            throw new InvalidOperationException("The first engine should be waiting to pull out.");

        // Let the first truck reach its far stand while the second waits for a gap.
        blocker.Position = new(ladderBay.X, blocker.Position.Z);
        while (lead.Status != "On scene" && town.elapsed < 90) Step();
        if (lead.Status != "On scene" || !ladder.Trip || ladder.Distance != 0 || scene.WaterAt >= 0)
            throw new InvalidOperationException("Expected only the lead engine at the scene.");
        town.CheckDriverBetweenEngines();

        var route = ladder.Route;
        var stop = route.Stops[^1];
        if (stop.ExitDistance is not double exit || exit <= route.Length)
            throw new InvalidOperationException("Expected the ladder to stop inside the normal junction exit.");
        var stand = route.At(route.Length);
        blocker.Position = stand.Position;
        blocker.Yaw = stand.Yaw;
        while (town.elapsed < 180 && (UpcomingStop(ladder) != stop || ladder.StopTime < 1)) Step();
        if (UpcomingStop(ladder) != stop || ladder.StopTime < 1 || ladder.Passed.Contains(stop.Node) ||
            town.HasExitRoom(ladder, stop))
            throw new InvalidOperationException("An occupied ladder stand must hold the truck at the last stop line.");

        // The same car back at the firehouse cannot block a finite route's exit.
        var wrapped = route.At(exit % route.Length);
        blocker.Position = wrapped.Position;
        blocker.Yaw = wrapped.Yaw;
        town.Society.RebuildSpatialIndex();
        if (!town.HasExitRoom(ladder, stop))
            throw new InvalidOperationException("A vehicle at the firehouse blocked the clear ladder stand.");
        blocker.Pending = true;
        while (fire.Current != null && town.elapsed < 450) Step();
        if (fire.Current != null || scene.WaterAt < 0 || Math.Abs(scene.ClearAt - scene.WaterAt - 120) > FixedStep)
            throw new InvalidOperationException("The engines did not complete suppression and return.");
        Console.WriteLine("PASS · delayed engine merge, ladder exit clearance and return to station");
    }

    private void CheckDriverBetweenEngines()
    {
        // A driver at the stop line cannot turn north past the lead engine.
        // Waiting there would block the second engine's only route to the fire.
        int Lane(int from, int to) => Parking.Lanes.Single(l => l.From == from && l.To == to).Id;
        var line = new Point(11.6, 67.65);
        var car = new Car { Id = 59, Position = line, Yaw = Math.PI / 2, StopTime = 30 };
        var destination = Lane(26, 27);
        var bay = Parking.Bays.First(b => b.LaneId == destination && b.CarId < 0);
        Society.FollowLanes(car, [Lane(17, 18), Lane(18, 22), Lane(22, 26), bay.LaneId], bay, null);
        Society.RebuildSpatialIndex();
        if (HasExitRoom(car, car.Route.Stops[0]))
            throw new InvalidOperationException("Expected the lead engine to obstruct this turn.");
        Parking.TryAlternateParking(car);
        if (car.Position != line || car.TargetBay != bay.Id || bay.CarId != car.Id ||
            car.Route.Stops[0].Node != 18 || car.Route.Stops[1].Node == 22 || !HasExitRoom(car, car.Route.Stops[0]))
            throw new InvalidOperationException("The driver must keep the reservation and take a clear turn.");
        bay.CarId = -1;
    }
}
