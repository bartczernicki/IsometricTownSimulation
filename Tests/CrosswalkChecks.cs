using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Layouts;
using IsometricTownSimulation.Residents;
using IsometricTownSimulation.Services.Police;
using IsometricTownSimulation.Transportation.Parking;
using IsometricTownSimulation.Transportation.Recovery;
using IsometricTownSimulation.Transportation.Roads;

namespace IsometricTownSimulation;

public sealed partial class TownSimulation
{
    internal void CheckBlockedFuelDeparture()
    {
        var car = cars.First(c => !c.Pending && c.CurrentBay >= 0 && c.Kind == "sedan");
        var source = car.CurrentBay;
        car.Occupants.Add(car.OwnerId);
        Fuel.StartJourney(car, new(10, -27));
        if (car.Id != Fuel.VehicleId || !car.Trip) throw new InvalidOperationException("Missing fuel booking");
        var pump = Parking.Bays[car.TargetBay];
        Parking.WaitForManeuver(car);
        elapsed += 91;
        Parking.WaitForManeuver(car);
        if (!car.Trip || pump.CarId != car.Id) throw new InvalidOperationException("Released an active fuel reservation");
        elapsed += 1;
        Parking.WaitForManeuver(car);
        if (car.Trip || !car.Parking || car.CurrentBay != source || Parking.Bays[source].CarId != car.Id ||
            pump.CarId != -1 || car.TargetBay != -1 || Fuel.FuelServiceSnapshot() != null)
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
            var center = streets[node].Position + new Point(-direction.Z, direction.X) * ParkingManager.LaneOffset;
            car.Position = center - direction * (line + StopGap + .4);
            car.Yaw = Math.Atan2(direction.X, direction.Z);
            car.Velocity = car.Cruise;
            car.Route = new();
            car.Route.AddLine(car.Position, center + direction * 18);
            car.Route.Stops.Add(new(node, line + StopGap, horizontal, line + StopGap + 9.4));
            Society.RebuildSpatialIndex();
        }

        void Tick()
        {
            elapsed += FixedStep;
            MoveCar(car, FixedStep, population);
            Check(car.Passed.Count > 0 || car.Distance <= line + 1e-6, "A driver overshot a closed crossing");
        }

        void CheckPassage()
        {
            for (var i = 0; i < 80 && car.Passed.Count == 0; i++)
            {
                Tick();
                Check(car.Velocity > car.Cruise * .95, "Unnecessary braking at a clear crossing");
            }
            Check(car.Passed.Count > 0, "Clear junction never admitted the driver");
        }

        ApproachJunction(13);
        var traits = Intelligence!.Residents[car.OwnerId].Personality;
        Check(Math.Abs(car.Cruise - 1.1 * (2.8 + traits.RiskTolerance * 1.5 - traits.Conscientiousness * .2)) < 1e-8,
            "Civilian cruising speed");
        car.Velocity = 0;
        Tick();
        Check(Math.Abs(car.Velocity - 1.1 * (1.4 + traits.RiskTolerance) * FixedStep) < 1e-8, "Civilian acceleration");
        Check(Society.DriverPace(cars.First(c => c.Kind == "bicycle")) == 1 && Society.DriverPace(cars[VehicleRecovery.Wrecker]) == 1 &&
            Society.DriverPace(cars[PoliceDispatch.Wagon]) == 1, "Bicycle and service speeds changed");

        Check(Layout.StopSigns.Length == 0 && Layout.SignalSites.Length == 4, "Shop signals must replace stop signs");
        foreach (var site in Layout.SignalSites)
        {
            ApproachJunction(site.Node);
            elapsed = 46 - site.Offset;
            CheckPassage();
            ApproachJunction(site.Node, false);
            elapsed = 69 - site.Offset;
            CheckPassage();
        }
        foreach (var arm in Layout.RemovedCrossings)
            Check(!walks[arm.Node * 4 + arm.Edge].Edges.Contains(arm.Node * 4 + (arm.Edge + 1) % 4), "Removed crossing still routed");
        Check(Layout.SidewalkEnds.Length == 24 && crosswalks.Count(c => c) == 90, "Incorrect number of crossings");
        foreach (var node in new[] { 28, 29, 30, 31 })
            Check(Enumerable.Range(node * 4, 4).All(i => !crosswalks[i]), $"Crossing on tunnel loop at node {node}");
        Check(crosswalks[12 * 4 + 3] && crosswalks[16 * 4 + 3], "Missing town-side crossings by the fire station");
        Check(crosswalks[15 * 4 + 1] && crosswalks[19 * 4 + 1], "Missing town-side crossings by the east loop");
        foreach (var arm in Layout.SidewalkEnds)
        {
            int a = arm.Node * 4 + arm.Edge, b = arm.Node * 4 + (arm.Edge + 1) % 4;
            Check(walks[a].Edges.Contains(b) && walks[b].Edges.Contains(a) && !IsCrosswalk(a, b) && !IsCrosswalk(b, a),
                "Road end must be a continuous sidewalk");
        }
        foreach (var node in Layout.SignalSites.Select(s => s.Node).Concat([13, 14, 17, 18]))
            Check(Enumerable.Range(node * 4, 4).All(i => crosswalks[i]), "Missing signal or school crossing");
        var seen = new HashSet<int> { 0 };
        var queue = new Queue<int>(seen);
        while (queue.TryDequeue(out var current))
            foreach (var next in walks[current].Edges)
                if (seen.Add(next)) queue.Enqueue(next);
        Check(seen.Count == walks.Count, "Unreachable sidewalk or entrance");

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
        n.VisitStage = "";
        n.Node = 9 * 4;
        n.Position = walks[n.Node].Position;
        n.Path = new ArraySegment<int>([n.Node + 1]);
        n.Crossing = false;
        elapsed = 21;
        Society.RebuildSpatialIndex();
        FollowWalkingPath(n, FixedStep, true);
        Check(!n.Crossing && n.State == "Waiting to cross", "Started walking on DONT WALK");
        Check(n.WaitingCrossing == n.Path[0] && n.CrossWaitBegan == elapsed, "Red light did not start the curb wait");

        // A stationary car can still occupy the crossing when the light changes.
        elapsed = 46;
        var parked = car.Position;
        car.Position = (n.Position + walks[n.Path[0]].Position) * .5;
        car.Velocity = 0;
        Society.RebuildSpatialIndex();
        FollowWalkingPath(n, FixedStep, true);
        Check(!n.Crossing && n.CrossWaitBegan == 21, "Blocked crosswalk ended or restarted the curb wait");
        car.Position = parked;
        car.Velocity = car.Cruise;
        Society.RebuildSpatialIndex();
        FollowWalkingPath(n, FixedStep, true);
        Check(n.Crossing && n.WaitingCrossing == -1, "No admission on a clear WALK");
        var step = n.Position.Distance(walks[n.Node].Position);
        var before = n.Position;
        elapsed = 64;
        FollowWalkingPath(n, FixedStep, true);
        Check(n.State == "Running across" && step > 0 && Math.Abs(before.Distance(n.Position) - 1.35 * step) < 1e-7,
            "A pedestrian caught by the light must run 35% faster");
        elapsed = 0;
        n.Node = 13 * 4;
        n.VisitStage = "";
        n.Position = walks[n.Node].Position;
        n.Path = new ArraySegment<int>([n.Node + 1]);
        n.WaitingCrossing = n.Path[0];
        n.State = "Waiting to cross";
        n.Crossing = false;
        reservations[13] = (0, 0, 0, 3);
        Society.RebuildSpatialIndex();
        CheckPassage(); // Parallel crosswalk on the opposite side.
        ApproachJunction(13);
        population = 1;
        n.Crossing = true;
        n.Position = streets[13].Position + new Point(0, -TownLayout.SidewalkOffset);
        Society.RebuildSpatialIndex();
        CheckPassage(); // Crossing actively, still outside the driver's path.
        n.Crossing = false;
        n.Position = walks[n.Node].Position;
        ApproachJunction(13);
        population = 1;
        n.Path = new ArraySegment<int>([n.Node + 3]);
        n.WaitingCrossing = n.Path[0];
        reservations[13] = (0, 0, 0, 3);
        Society.RebuildSpatialIndex();
        for (var i = 0; i < 48; i++) Tick();
        Check(car.Velocity == 0 && car.Passed.Count == 0, "Ignored a pedestrian's turn");
        FollowWalkingPath(n, FixedStep, true);
        Check(n.Crossing, "Walker failed to claim an available crossing");
        for (var i = 0; i < 30; i++) Tick();
        Check(car.Passed.Count == 0, "Entered before a walker cleared the crossing");
        // The walker is still crossing, but the remaining steps are beyond the lane.
        n.Position = streets[13].Position + new Point(-TownLayout.SidewalkOffset, 3.8);
        Society.RebuildSpatialIndex();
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
        Society.RebuildSpatialIndex();
        for (var i = 0; i < 50; i++) Tick();
        Check(car.Passed.Count == 0, "Took another driver's reservation");
        blocker.Passed.Clear();
        blocker.Position = car.Route.At(line + StopGap + 9.4).Position;
        blocker.Yaw = car.Yaw;
        Society.RebuildSpatialIndex();
        Tick();
        Check(car.Passed.Count == 0, "Blocked exit ignored");
        blocker.Pending = true;
        Society.RebuildSpatialIndex();
        Tick();
        Check(car.Passed.Contains(13), "Failed to take a newly clear exit");

        // Opposing traffic can be in the junction simultaneously. Both grants
        // must still protect their owners from a third, crossing driver.
        ApproachJunction(13);
        var center = streets[13].Position;
        blocker.Trip = true;
        blocker.Pending = blocker.Parking = false;
        blocker.CurrentBay = blocker.TargetBay = -1;
        blocker.Position = center + new Point(4, -ParkingManager.LaneOffset);
        blocker.Yaw = -Math.PI / 2;
        blocker.Distance = blocker.StopTime = 0;
        blocker.Route = new();
        blocker.Route.AddLine(blocker.Position, center + new Point(-16, -ParkingManager.LaneOffset));
        blocker.Route.Stops.Add(new(13, 4, true));
        blocker.Passed.Add(13);
        reservations[13] = (blocker.Id, 10, 10, 13);
        Society.RebuildSpatialIndex();
        CheckPassage();
        var third = cars[1];
        third.Distance = 0;
        third.Route = new();
        third.Route.AddLine(center + new Point(-ParkingManager.LaneOffset, -9), center + new Point(-ParkingManager.LaneOffset, 15));
        var vertical = new Stop(13, 9);
        car.Passed.Clear();
        Check(Maneuvers.JunctionBlocked(third, vertical), "An older grant was lost when admitting an opposite lane");
        blocker.Position = blocker.Route.At(10).Position;
        blocker.Distance = 10;
        Check(!Maneuvers.JunctionBlocked(third, vertical), "Outgoing car held an already clear path");
        blocker.Passed.Clear();
        blocker.Trip = false;
        blocker.StopTime = 10;
        blocker.Distance = 0;
        blocker.Position = center + new Point(8, -ParkingManager.LaneOffset);
        Society.RebuildSpatialIndex();
        Check(!OlderLaneWaiter(car, car.Route.Stops[0]), "Inactive vehicle held a place in the queue");

        ApproachJunction(13);
        car.DepartureEnd = line + 1;
        reservations[13] = (0, 0, 0, 3);
        Check(Maneuvers.AdmitManeuver(car), "Empty crossing delayed a near-corner pullout");
        foreach (var vehicle in new[] { car, cars.First(c => c.Kind == "bicycle"), cars[PoliceDispatch.Wagon], cars[VehicleRecovery.Wrecker] })
        {
            car = vehicle;
            traffic = car.Id + 1;
            ApproachJunction(5);
            CheckPassage();
            ApproachJunction(6);
            car.DepartureEnd = line + 1;
            car.Velocity = 0;
            Check(!Maneuvers.AdmitManeuver(car), "A pullout ran a red signal");
            elapsed = 23;
            Check(Maneuvers.AdmitManeuver(car), "A pullout missed a clear green");
            ApproachJunction(13);
            car.DepartureEnd = line + 1;
            population = 1;
            n.Crossing = true;
            Society.RebuildSpatialIndex();
            Check(!Maneuvers.AdmitManeuver(car), "A near-corner pullout cut off a pedestrian");
        }
        Console.WriteLine("Clear crossings, shop signals, lights, pedestrian priority and blocked exits passed.");
    }
}
