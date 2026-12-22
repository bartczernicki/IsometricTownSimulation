using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Residents;
using IsometricTownSimulation.Transportation.Vehicles;

namespace IsometricTownSimulation.Services.Fuel;

/// <summary>
/// Directs vehicles to the pumps and coordinates the attendant, refuelling, and departure.
/// </summary>
internal sealed class FuelService(TownSimulation town)
{
    internal int VehicleId { get; set; } = -1;
    internal double FillingSince => fillingSince;
    internal Point PumpStand => pumpStand;

    internal bool AtFuelService(int id) => id == VehicleId;

    // One mechanic serves the next eligible driver. Nobody queues in the road.
    internal const int Mechanic = 2;
    private const double FillingDuration = 13;
    private double nextService, reachedPump = -1, fillingSince = -1;
    private Point pumpStand, originalDestination;
    private bool returningToGarage;
    internal bool StationOpen => town.Hour >= 6 && town.Hour < 22;

    internal void StartJourney(Car car, Point destination)
    {
        if (VehicleId < 0 && StationOpen && town.Elapsed >= nextService && town.Population > Mechanic &&
            !town.Residents[Mechanic].VehicleId.HasValue && car.Kind != "bicycle" &&
            town.Brain.Residents[car.OwnerId].Appearance?.Category != "child" &&
            town.Parking.TryPlanFuelStop(car, destination))
        {
            VehicleId = car.Id;
            originalDestination = destination;
            var bay = town.Parking.Bays[car.TargetBay];
            pumpStand = new(bay.Position.X + .96, bay.Position.Z - 1.92);
            return;
        }
        town.Society.PlanTrip(car, destination);
    }

    internal bool AtPump(Car car) => car.Id == VehicleId && !car.Trip && car.CurrentBay >= 0 &&
        town.Parking.Bays[car.CurrentBay].IsService && car.Velocity < .1;

    internal void Update(IntelligenceWorld brain)
    {
        if (VehicleId < 0) return;
        var car = town.Cars[VehicleId];
        if (car.Pending || car.Id >= town.Traffic || car.Occupants.Count == 0)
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
        if (reachedPump < 0) reachedPump = town.Elapsed;
        var mechanic = town.Residents[Mechanic];
        var ready = mechanic.Position.Distance(pumpStand) < .05 && !mechanic.Walking && !car.Broken;
        if (!StationOpen || town.Population <= Mechanic || (fillingSince < 0 && town.Elapsed - reachedPump > 40) ||
            (fillingSince >= 0 && town.Elapsed - fillingSince >= FillingDuration))
        {
            if (car.Broken) return;
            EndService(brain);
            town.Society.PlanTrip(car, originalDestination);
            return;
        }
        brain.SetFuelService(pumpStand.X, pumpStand.Z);
        if (ready && fillingSince < 0) fillingSince = town.Elapsed;
        if (!ready) fillingSince = -1;
    }

    internal void EndService(IntelligenceWorld brain)
    {
        brain.SetFuelService(null, null);
        returningToGarage = town.Residents[Mechanic].Position.Distance(pumpStand) < 2.5;
        nextService = town.Elapsed + 50 + VehicleId % 31;
        VehicleId = -1;
        reachedPump = fillingSince = -1;
    }

    internal bool AttendFuelPump(Resident n, double dt)
    {
        if (n.Id != Mechanic || n.VisitStage.Length != 0 ||
            n.VehicleId.HasValue || n.Crossing || n.Path.Count != 0) return false;
        var counter = new Point(33, 33.4);
        if (!returningToGarage && (VehicleId < 0 || !StationOpen ||
            town.Cars[VehicleId].Position.Distance(pumpStand) > 24 || n.Position.Distance(counter) > 7.2)) return false;
        // Use the aisle behind the pumps. The east island blocks a diagonal approach.
        var corner = new Point(pumpStand.X, counter.Z);
        var target = returningToGarage ? (n.Position.Z > counter.Z + .04 ? corner : counter) :
            Math.Abs(n.Position.X - pumpStand.X) > .04 ? corner : pumpStand;
        var delta = target - n.Position;
        n.ActionProgress = 0;
        if (delta.Length > .04)
        {
            var next = n.Position + delta.Normalized * Math.Min(delta.Length, dt * n.Pace);
            if (town.Society.NearbyCars(next, 6).Any(c => Society.InsideVehicle(next, c))) return false;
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
            if (fillingSince >= 0) n.ActionProgress = Math.Clamp((town.Elapsed - fillingSince) / FillingDuration, 0, 1);
        }
        return true;
    }

    internal ServicePose? FuelServiceSnapshot()
    {
        if (VehicleId < 0 || town.Cars[VehicleId].Pending || VehicleId >= town.Traffic) return null;
        var phase = !AtPump(town.Cars[VehicleId]) ? "approaching" :
            fillingSince < 0 || !StationOpen ? "waiting" : "filling";
        return new(VehicleId, Mechanic, pumpStand.X - .96, phase,
            phase == "filling" ? Math.Clamp((town.Elapsed - fillingSince) / FillingDuration, 0, 1) : 0);
    }
}
