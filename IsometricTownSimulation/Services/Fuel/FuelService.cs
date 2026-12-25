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

    /// <summary>
    /// Plans a fuel stop for an eligible trip when the pump is available.
    /// Stores the original destination for departure or routes directly there if no stop is possible.
    /// </summary>
    /// <param name="car">The occupied vehicle starting the trip.</param>
    /// <param name="destination">The intended destination after any fuel stop.</param>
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

    /// <summary>
    /// Checks that the assigned vehicle has completed its trip and settled into a service bay.
    /// </summary>
    /// <param name="car">The vehicle to test for arrival.</param>
    /// <returns><see langword="true"/> once the vehicle is parked and nearly stationary at the pump.</returns>
    internal bool AtPump(Car car) => car.Id == VehicleId && !car.Trip && car.CurrentBay >= 0 &&
        town.Parking.Bays[car.CurrentBay].IsService && car.Velocity < .1;

    /// <summary>
    /// Calls the attendant as the vehicle approaches and times filling only while the attendant is ready.
    /// Releases the vehicle after filling, a timeout or closing time once it can drive away.
    /// </summary>
    /// <param name="brain">The resident controller that directs the mechanic to and from the pump.</param>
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

    /// <summary>
    /// Clears the pump assignment, prepares the mechanic's return and sets a delay before the next stop.
    /// </summary>
    /// <param name="brain">The controller whose fuel service request should be cleared.</param>
    internal void EndService(IntelligenceWorld brain)
    {
        brain.SetFuelService(null, null);
        returningToGarage = town.Residents[Mechanic].Position.Distance(pumpStand) < 2.5;
        nextService = town.Elapsed + 50 + VehicleId % 31;
        VehicleId = -1;
        reachedPump = fillingSince = -1;
    }

    /// <summary>
    /// Guides the mechanic along the aisle between the garage and the pump
    /// and updates the filling gesture while the vehicle is being served.
    /// </summary>
    /// <param name="n">The resident whose movement is being processed.</param>
    /// <param name="dt">The duration of this step in simulation seconds.</param>
    /// <returns><see langword="true"/> if fuel service handled movement or work at the pump for this step.</returns>
    internal bool AttendFuelPump(Resident n, double dt)
    {
        if (n.Id != Mechanic || n.VisitStage.Length != 0 ||
            n.VehicleId.HasValue || n.Crossing || n.Path.Count != 0) return false;
        var counter = new Point(33, 33.4);
        if (!returningToGarage && (VehicleId < 0 || !StationOpen ||
            town.Cars[VehicleId].Position.Distance(pumpStand) > 24 || n.Position.Distance(counter) > 7.2)) return false;
        // Use the aisle behind the pumps. The east island blocks a diagonal approach.
        var corner = new Point(pumpStand.X, 33.1);
        var besidePump = Math.Abs(n.Position.X - pumpStand.X) <= .04;
        var target = returningToGarage ? counter : pumpStand;
        if (returningToGarage ? besidePump && n.Position.Z > corner.Z + .04 : !besidePump)
            target = corner;
        var delta = target - n.Position;
        n.ActionProgress = 0;
        if (delta.Length > .04)
        {
            var next = n.Position + delta.Normalized * Math.Min(delta.Length, dt * n.Pace);
            if (!town.SceneGeometry.WalkingPathClear(n.Position, next) || town.Society.VehicleBlocksStep(n.Position, next)) return false;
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

    /// <summary>
    /// Samples the approach, wait or filling phase for the service animation.
    /// </summary>
    /// <returns>The participants, pump location and progress, or <see langword="null"/> without an active vehicle.</returns>
    internal ServicePose? FuelServiceSnapshot()
    {
        if (VehicleId < 0 || town.Cars[VehicleId].Pending || VehicleId >= town.Traffic) return null;
        var phase = !AtPump(town.Cars[VehicleId]) ? "approaching" :
            fillingSince < 0 || !StationOpen ? "waiting" : "filling";
        return new(VehicleId, Mechanic, pumpStand.X - .96, phase,
            phase == "filling" ? Math.Clamp((town.Elapsed - fillingSince) / FillingDuration, 0, 1) : 0);
    }
}
