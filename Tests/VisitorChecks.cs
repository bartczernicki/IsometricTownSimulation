using IsometricTownSimulation.Layouts;
using IsometricTownSimulation.Residents;
using IsometricTownSimulation.Transportation.Parking;
using IsometricTownSimulation.Transportation.Vehicles;

namespace IsometricTownSimulation;

public sealed partial class TownSimulation
{
    private void CheckVisitorClearance()
    {
        foreach (var v in Visitors.Vehicles)
        {
            if (v.Pending) continue;
            if (!ParkingManager.ClearOfBuildings(v.Position, v.Position, v.Yaw, v.Kind))
                throw new InvalidOperationException($"Visitor {v.Id} clipped a building at {v.Position.X:F2},{v.Position.Z:F2}.");
            foreach (var other in Visitors.ActiveRoadUsers())
                if (other != v && Society.VehicleFootprintsOverlap(v.Position, v.Yaw, other.Position, other.Yaw, v.Kind, other.Kind))
                    throw new InvalidOperationException($"Visitor {v.Id} at {v.Position.X:F2},{v.Position.Z:F2} overlapped {other.Id} at {other.Position.X:F2},{other.Position.Z:F2}.");
            foreach (var n in neighbors.Take(population))
                if (n.VisitStage != "inside" && !n.VehicleId.HasValue && Society.VehicleClearance(n.Position, v) < -.01)
                    throw new InvalidOperationException($"Visitor {v.Id} overlapped walker {n.Id} at {n.Position.X:F2},{n.Position.Z:F2}.");
        }
    }

    internal void CheckVisitors()
    {
        static void Check(bool ok, string problem)
        {
            if (!ok) throw new InvalidOperationException(problem);
        }

        // Isolate the physical trip from the owner's shift and handoff. Keep
        // the local parked cars and real road reservations throughout.
        population = 0;
        void Tick()
        {
            elapsed += FixedStep;
            Society.RebuildSpatialIndex();
            Visitors.Step(FixedStep);
            CheckVisitorClearance();
        }

        void Follow(Car car)
        {
            var start = elapsed;
            var last = -1;
            foreach (var stop in car.Route.Stops)
            {
                if (last >= 0) Check(streets[last].Edges.Contains(stop.Node), "Visitor skipped a road segment");
                last = stop.Node;
            }
            while (car.Trip && elapsed - start < 90)
            {
                var before = car.Position;
                Tick();
                Check(car.Position.Distance(before) <= car.Cruise * FixedStep + 1e-6, "Vehicle skipped along the road");
                foreach (var stop in car.Route.Stops)
                    if (car.Position.Distance(streets[stop.Node].Position) < 7)
                        Check(reservations[stop.Node].Car == car.Id && OccupiesIntersection(car.Id, stop.Node),
                            "A visitor entered without owning the intersection");
            }
            Check(!car.Trip, $"Visitor {car.Id} stuck at {car.Position.X:F2},{car.Position.Z:F2} · {car.Status}");
        }

        Check(Layout.VisitorGates.Count == 2 && Layout.VisitorGates.All(g =>
            Math.Abs(g.X) > RoadX[^1] + StopGap && g.Z == RoadZ[4]), "Gateways need both an approach and a crossing");
        foreach (var stop in TownLayout.LoadingStops)
        {
            Check(Visitors.TrySendDelivery(stop.Site), "Missed truck");
            var truck = Visitors.DeliveryTruck(stop.Site)!;
            Check(!Visitors.TrySendDelivery(stop.Site) && !Visitors.SendDeliveryAway(stop.Site) && !Visitors.TryEnterTown(Visitors.Vehicles[0], -1),
                "Duplicated truck, early departure or occupied gateway");
            Follow(truck);
            Check(Visitors.DeliveryAtCurb(stop.Site) && truck.Velocity == 0 && truck.Position.Distance(stop.Curb) < .01 &&
                Math.Abs(truck.Yaw + Math.PI / 2) < .01 && truck.CurrentBay < 0, "Delivery did not stop at its curb");
            for (var i = 0; i < 80; i++) Tick();
            Check(truck.Position.Distance(stop.Curb) < .01 && Visitors.SendDeliveryAway(stop.Site), "Truck moved during unloading");
            Follow(truck);
            Check(Visitors.DeliveryTruck(stop.Site) == null && truck.Position.X == -TownLayout.VisitorGateX, "Premature truck retirement");
        }

        foreach (var path in Visitors.ThroughRoutes)
        {
            var east = Visitors.Vehicles[0];
            var west = Visitors.Vehicles[1];
            Check(Visitors.TryEnterTown(east, 1) && Visitors.TryEnterTown(west, -1), "Missing simultaneous visitors");
            Visitors.RouteVisitor(east, path.Reverse().ToArray(), 1);
            Visitors.RouteVisitor(west, path, -1);
            Follow(east);
            Follow(west);
            Check(!Visitors.ActiveVisitors().Any() && east.Position.X == TownLayout.VisitorGateX && west.Position.X == -TownLayout.VisitorGateX,
                "Through cars must leave via opposite gates");
        }

        population = 1;
        var walker = neighbors[0];
        walker.Node = 31 * 4;
        walker.Position = walks[walker.Node].Position;
        walker.VisitStage = "";
        walker.Crossing = true;
        Check(Visitors.TrySendDelivery("market"), "Missing crosswalk test truck");
        var waiting = Visitors.DeliveryTruck("market")!;
        for (var i = 0; i < 160; i++) Tick();
        Check(waiting.Passed.Count == 0 && waiting.Velocity == 0 && waiting.Position.X >= TownLayout.OuterAvenue + StopGap,
            "Delivery failed to stop for an outer crossing");
        walker.Crossing = false;
        for (var i = 0; i < 40; i++) Tick();
        Check(waiting.Passed.Contains(31), "Delivery failed to resume after the crossing cleared");
        Configure("traffic", 0);
        Check(!Visitors.ActiveVisitors().Any() && !Visitors.TrySendDelivery("market") && reservations.Values.All(r => r.Car < Visitors.FirstVisitor),
            "Disabling traffic must clear visitors and their junction reservations");

        var moving = CreateGame(1946);
        moving.Configure("eventFrequency", 0);
        moving.Configure("people", 0);
        moving.Configure("dayCycle", false);
        foreach (var h in new[] { 10, 23 })
        {
            moving.Configure("time", h);
            Check(!moving.Visitors.ActiveVisitors().Any(), "Clock edit retained a visitor");
            moving.Advance(0);
            Check(moving.Visitors.ActiveVisitors().Count() == (h == 10 ? 1 : 0),
                "Daytime edits should resume one through trip and keep the quiet night schedule");
            var entering = moving.Visitors.Vehicles.Select(c => c.Revision).ToArray();
            var start = moving.elapsed;
            var max = h == 10 ? 120 : 240;
            // Measure the next normal arrival separately from the trip already underway.
            while (!moving.Visitors.ActiveVisitors().Any(c => c.Revision != entering[c.Id - Visitors.FirstVisitor]) &&
                moving.elapsed - start <= max) moving.Advance(.25);
            Check(moving.elapsed - start >= max - 60 && moving.elapsed - start <= max + .3 &&
                moving.Visitors.ActiveVisitors().Count() is 1 or 2 && moving.Visitors.ActiveVisitors().All(c => c.Kind == "sedan"),
                "Unexpected through traffic count or day/night cadence");
            moving.Configure("paused", true);
            var visitor = moving.Visitors.ActiveVisitors().First();
            var position = visitor.Position;
            moving.Advance(.25);
            Check(visitor.Position == position, "Paused through car kept driving");
            moving.Configure("paused", false);
        }
        Console.WriteLine("PASS · both gateways, through routes, crossing priority, three loading stops, cadence, pause and reset");
    }
}
