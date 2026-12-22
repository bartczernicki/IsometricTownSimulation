using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Residents;
using IsometricTownSimulation.Services.Fuel;
using IsometricTownSimulation.Transportation.Vehicles;

namespace IsometricTownSimulation;

public sealed partial class TownSimulation
{
    internal bool AtFuelService(int id) => id == serviceCar;

    // One mechanic serves the next eligible driver. Nobody queues in the road.
    private const int Mechanic = 2;
    private const double FillingDuration = 13;
    private int serviceCar = -1;
    private double nextService, reachedPump = -1, fillingSince = -1;
    private Point pumpStand, originalDestination;
    private bool returningToGarage;
    private bool StationOpen => hour >= 6 && hour < 22;

    private void StartJourney(Car car, Point destination)
    {
        if (serviceCar < 0 && StationOpen && elapsed >= nextService && population > Mechanic &&
            !neighbors[Mechanic].VehicleId.HasValue && car.Kind != "bicycle" &&
            intelligence!.Residents[car.OwnerId].Appearance?.Category != "child" &&
            TryPlanFuelStop(car, destination))
        {
            serviceCar = car.Id;
            originalDestination = destination;
            var bay = parkingBays[car.TargetBay];
            pumpStand = new(bay.Position.X + .96, bay.Position.Z - 1.92);
            return;
        }
        PlanTrip(car, destination);
    }

    private bool AtPump(Car car) => car.Id == serviceCar && !car.Trip && car.CurrentBay >= 0 &&
        parkingBays[car.CurrentBay].IsService && car.Velocity < .1;

    private void UpdateFuelService(IntelligenceWorld brain)
    {
        if (serviceCar < 0) return;
        var car = cars[serviceCar];
        if (car.Pending || car.Id >= traffic || car.Occupants.Count == 0)
        {
            EndService(brain);
            return;
        }
        // Finish an already admitted maneuver even if the shop closes in transit.
        var arrived = AtPump(car);
        if (!arrived)
        {
            if (car.TargetBay >= 0 && StationOpen && car.Position.Distance(pumpStand) < 24)
                brain.SetFuelService(pumpStand.X, pumpStand.Z);
            return;
        }
        if (reachedPump < 0) reachedPump = elapsed;
        var mechanic = neighbors[Mechanic];
        var ready = mechanic.Position.Distance(pumpStand) < .05 && !mechanic.Walking && !car.Broken;
        if (!StationOpen || population <= Mechanic || (fillingSince < 0 && elapsed - reachedPump > 40) ||
            (fillingSince >= 0 && elapsed - fillingSince >= FillingDuration))
        {
            if (car.Broken) return;
            EndService(brain);
            PlanTrip(car, originalDestination);
            return;
        }
        brain.SetFuelService(pumpStand.X, pumpStand.Z);
        if (ready && fillingSince < 0) fillingSince = elapsed;
        if (!ready) fillingSince = -1;
    }

    private void EndService(IntelligenceWorld brain)
    {
        brain.SetFuelService(null, null);
        returningToGarage = neighbors[Mechanic].Position.Distance(pumpStand) < 2.5;
        nextService = elapsed + 50 + serviceCar % 31;
        serviceCar = -1;
        reachedPump = fillingSince = -1;
    }

    private bool AttendFuelPump(Resident n, double dt)
    {
        if (n.Id != Mechanic || n.VisitStage.Length != 0 ||
            n.VehicleId.HasValue || n.Crossing || n.Path.Count != 0) return false;
        var counter = new Point(33, 33.4);
        if (!returningToGarage && (serviceCar < 0 || !StationOpen ||
            cars[serviceCar].Position.Distance(pumpStand) > 24 || n.Position.Distance(counter) > 7.2)) return false;
        // Use the aisle behind the pumps. The east island blocks a diagonal approach.
        var corner = new Point(pumpStand.X, counter.Z);
        var target = returningToGarage ? (n.Position.Z > counter.Z + .04 ? corner : counter) :
            Math.Abs(n.Position.X - pumpStand.X) > .04 ? corner : pumpStand;
        var delta = target - n.Position;
        n.ActionProgress = 0;
        if (delta.Length > .04)
        {
            var next = n.Position + delta.Normalized * Math.Min(delta.Length, dt * n.Pace);
            if (NearbyCars(next, 6).Any(c => InsideVehicle(next, c))) return false;
            n.Position = next;
            n.Yaw = Math.Atan2(delta.X, delta.Z);
            n.State = returningToGarage ? "Returning the nozzle" : "Walking to the pump";
            n.Walking = true;
        }
        else
        {
            if (returningToGarage) { returningToGarage = false; return false; }
            n.Walking = false;
            n.Yaw = 0;
            n.State = fillingSince >= 0 ? "Pumping gasoline" : "Ready at the pump";
            if (fillingSince >= 0) n.ActionProgress = Math.Clamp((elapsed - fillingSince) / FillingDuration, 0, 1);
        }
        return true;
    }

    private ServicePose? FuelServiceSnapshot()
    {
        if (serviceCar < 0 || cars[serviceCar].Pending || serviceCar >= traffic) return null;
        var phase = !AtPump(cars[serviceCar]) ? "approaching" :
            fillingSince < 0 || !StationOpen ? "waiting" : "filling";
        return new(serviceCar, Mechanic, pumpStand.X - .96, phase,
            phase == "filling" ? Math.Clamp((elapsed - fillingSince) / FillingDuration, 0, 1) : 0);
    }
}
