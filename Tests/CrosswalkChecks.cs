namespace Americana.Simulation;

public sealed partial class TownSimulation
{
    internal void CheckBlockedFuelDeparture()
    {
        var car = cars.First(c => !c.Pending && c.CurrentBay >= 0 && c.Kind == "sedan");
        var source = car.CurrentBay;
        car.Occupants.Add(car.OwnerId);
        StartJourney(car, new(10, -27));
        if (car.Id != serviceCar || !car.Trip) throw new InvalidOperationException("Missing fuel booking");
        var pump = parkingBays[car.TargetBay];
        WaitForManeuver(car);
        elapsed += 91;
        WaitForManeuver(car);
        if (!car.Trip || pump.CarId != car.Id) throw new InvalidOperationException("Released an active fuel reservation");
        elapsed += 1;
        WaitForManeuver(car);
        if (car.Trip || !car.Parking || car.CurrentBay != source || parkingBays[source].CarId != car.Id ||
            pump.CarId != -1 || car.TargetBay != -1 || FuelServiceSnapshot() != null)
            throw new InvalidOperationException("Blocked departure stranded a motorist or the attendant");
    }

    // Isolate one approach while using the real driver, signal, reservation,
    // parking and footprint checks. Each scenario starts six metres before the line.
    internal void CheckCrosswalks()
    {
        static void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }

        var car = cars[4];
        traffic = car.Id + 1;
        const double line = 6;
        void ApproachJunction(int node, bool horizontal = true, int sign = 1)
        {
            population = 0;
            elapsed = 0;
            reservations.Clear();
            foreach (var other in cars.Take(traffic)) other.Pending = other != car;
            car.Parking = false;
            car.Trip = true;
            car.CurrentBay = car.TargetBay = -1;
            car.Passed.Clear();
            car.Distance = car.StopTime = car.DepartureEnd = car.ManeuverUntil = car.ManeuverRetry = 0;
            car.ParkingStart = double.MaxValue;
            var direction = horizontal ? new Point(sign, 0) : new Point(0, sign);
            var center = streets[node].Position + new Point(-direction.Z, direction.X) * LaneOffset;
            car.Position = center - direction * (line + StopGap + .4);
            car.Yaw = Math.Atan2(direction.X, direction.Z);
            car.Velocity = car.Cruise;
            car.Route = new();
            car.Route.AddLine(car.Position, center + direction * 18);
            car.Route.Stops.Add(new(node, line + StopGap, horizontal, line + StopGap + 9.4));
            RebuildSpatialIndex();
        }

        void Tick()
        {
            elapsed += FixedStep;
            MoveCar(car, FixedStep, population);
            Check(car.Passed.Count > 0 || car.Distance <= line + 1e-6, "A driver overshot a closed crossing");
        }

        void CheckPassage(bool posted = false)
        {
            var stopped = 0;
            for (var i = 0; i < 80 && car.Passed.Count == 0; i++)
            {
                Tick();
                if (car.Velocity == 0) stopped++;
                if (!posted) Check(car.Velocity > car.Cruise * .95, "Unnecessary braking at a clear crossing");
            }
            Check(car.Passed.Count > 0, "Clear junction never admitted the driver");
            if (posted) Check(stopped * FixedStep is >= .25 and <= .35, "Stop sign needs a quarter-second complete stop");
        }

        ApproachJunction(13);
        var traits = intelligence!.Residents[car.OwnerId].Personality;
        Check(Math.Abs(car.Cruise - 1.1 * (2.8 + traits.RiskTolerance * 1.5 - traits.Conscientiousness * .2)) < 1e-8,
            "Civilian cruising speed");
        car.Velocity = 0;
        Tick();
        Check(Math.Abs(car.Velocity - 1.1 * (1.4 + traits.RiskTolerance) * FixedStep) < 1e-8, "Civilian acceleration");
        Check(DriverPace(cars.First(c => c.Kind == "bicycle")) == 1 && DriverPace(cars[Wrecker]) == 1 &&
            DriverPace(cars[Wagon]) == 1, "Bicycle and service speeds changed");

        var signs = Layout.StopSigns;
        Check(signs.Length == 4, "Expected two posted shop corners");
        foreach (var site in signs)
        {
            var offset = new Point(site.X, site.Z) - streets[site.Node].Position;
            Check(site.Node is 5 or 6 && offset.X * site.DirectionX < -4 && offset.Z * site.DirectionX > 3.5,
                "A stop post is on the wrong approach");
            ApproachJunction(site.Node, true, site.DirectionX);
            CheckPassage(posted: true);
            ApproachJunction(site.Node, false, site.DirectionX);
            CheckPassage();
        }

        ApproachJunction(9); // Green.
        CheckPassage();
        ApproachJunction(13);
        reservations[13] = (0, 0, 0, 3); // An unused pedestrian window.
        CheckPassage();
        ApproachJunction(9);
        elapsed = 18 - (line - .6) / car.Cruise; // Amber just before reaching the line, then all-red and cross traffic.
        while (elapsed < 45.9) Tick();
        Check(car.Velocity == 0 && car.Passed.Count == 0, "Entered against the signal");
        for (var i = 0; i < 4; i++) Tick();
        Check(car.Passed.Contains(9), "A stopped driver hesitated after the light changed");

        ApproachJunction(13);
        population = 1;
        var n = neighbors[0];
        n.Node = 13 * 4;
        n.VisitStage = "";
        n.Position = walks[n.Node].Position;
        n.Path = new ArraySegment<int>([n.Node + 1]);
        n.WaitingCrossing = n.Path[0];
        n.State = "Waiting to cross";
        n.Crossing = false;
        reservations[13] = (0, 0, 0, 3);
        RebuildSpatialIndex();
        CheckPassage(); // Parallel crosswalk on the opposite side.
        ApproachJunction(13);
        population = 1;
        n.Crossing = true;
        n.Position = streets[13].Position + new Point(0, -TownLayout.SidewalkOffset);
        RebuildSpatialIndex();
        CheckPassage(); // Crossing actively, still outside the driver's path.
        n.Crossing = false;
        n.Position = walks[n.Node].Position;
        ApproachJunction(13);
        population = 1;
        n.Path = new ArraySegment<int>([n.Node + 3]);
        n.WaitingCrossing = n.Path[0];
        reservations[13] = (0, 0, 0, 3);
        RebuildSpatialIndex();
        for (var i = 0; i < 48; i++) Tick();
        Check(car.Velocity == 0 && car.Passed.Count == 0, "Ignored a pedestrian's turn");
        FollowWalkingPath(n, FixedStep, true);
        Check(n.Crossing, "Walker failed to claim an available crossing");
        for (var i = 0; i < 30; i++) Tick();
        Check(car.Passed.Count == 0, "Entered before a walker cleared the crossing");
        // The walker is still crossing, but the remaining steps are beyond the lane.
        n.Position = streets[13].Position + new Point(-TownLayout.SidewalkOffset, 3.8);
        RebuildSpatialIndex();
        Tick();
        Check(car.Passed.Contains(13), "Hesitated after a walker cleared the crossing");
        Check(Math.Abs(car.Velocity - 1.25 * 1.1 * (1.4 + traits.RiskTolerance) * FixedStep) < 1e-8,
            "Slow restart after a pedestrian crossed");
        n.Crossing = false;
        n.Position = walks[n.Node].Position;

        ApproachJunction(13);
        var blocker = cars[0];
        blocker.Pending = false;
        blocker.Position = streets[13].Position;
        blocker.Passed.Add(13);
        reservations[13] = (blocker.Id, 0, 0, 0);
        RebuildSpatialIndex();
        for (var i = 0; i < 50; i++) Tick();
        Check(car.Passed.Count == 0, "Took another driver's reservation");
        blocker.Passed.Clear();
        blocker.Position = car.Route.At(line + StopGap + 9.4).Position;
        blocker.Yaw = car.Yaw;
        RebuildSpatialIndex();
        Tick();
        Check(car.Passed.Count == 0, "Blocked exit ignored");
        blocker.Pending = true;
        RebuildSpatialIndex();
        Tick();
        Check(car.Passed.Contains(13), "Failed to take a newly clear exit");

        // Opposing traffic can be in the junction simultaneously. Both grants
        // must still protect their owners from a third, crossing driver.
        ApproachJunction(13);
        var center = streets[13].Position;
        blocker.Trip = true;
        blocker.Pending = blocker.Parking = false;
        blocker.CurrentBay = blocker.TargetBay = -1;
        blocker.Position = center + new Point(4, -LaneOffset);
        blocker.Yaw = -Math.PI / 2;
        blocker.Distance = blocker.StopTime = 0;
        blocker.Route = new();
        blocker.Route.AddLine(blocker.Position, center + new Point(-16, -LaneOffset));
        blocker.Route.Stops.Add(new(13, 4, true));
        blocker.Passed.Add(13);
        reservations[13] = (blocker.Id, 10, 10, 13);
        RebuildSpatialIndex();
        CheckPassage();
        var third = cars[1];
        third.Distance = 0;
        third.Route = new();
        third.Route.AddLine(center + new Point(-LaneOffset, -9), center + new Point(-LaneOffset, 15));
        var vertical = new Stop(13, 9);
        car.Passed.Clear();
        Check(JunctionBlocked(third, vertical), "An older grant was lost when admitting an opposite lane");
        blocker.Position = blocker.Route.At(10).Position;
        blocker.Distance = 10;
        Check(!JunctionBlocked(third, vertical), "Outgoing car held an already clear path");
        blocker.Passed.Clear();
        blocker.Trip = false;
        blocker.StopTime = 10;
        blocker.Distance = 0;
        blocker.Position = center + new Point(8, -LaneOffset);
        RebuildSpatialIndex();
        Check(!OlderLaneWaiter(car, car.Route.Stops[0]), "Inactive vehicle held a place in the queue");

        ApproachJunction(13);
        car.DepartureEnd = line + 1;
        reservations[13] = (0, 0, 0, 3);
        Check(AdmitManeuver(car), "Empty crossing delayed a near-corner pullout");
        foreach (var vehicle in new[] { car, cars.First(c => c.Kind == "bicycle"), cars[Wagon], cars[Wrecker] })
        {
            car = vehicle;
            traffic = car.Id + 1;
            ApproachJunction(5);
            CheckPassage(posted: true);
            ApproachJunction(6);
            car.DepartureEnd = line + 1;
            car.Velocity = 0;
            Check(!AdmitManeuver(car), "A posted pullout skipped the stop");
            car.StopTime = PostedStopSeconds;
            Check(AdmitManeuver(car), "A posted pullout failed to proceed when clear");
            ApproachJunction(13);
            car.DepartureEnd = line + 1;
            population = 1;
            n.Crossing = true;
            RebuildSpatialIndex();
            Check(!AdmitManeuver(car), "A near-corner pullout cut off a pedestrian");
        }
        Console.WriteLine("Clear crossings, posted stops, lights, pedestrian priority and blocked exits passed.");
    }
}
