using Americana.Simulation.Intelligence;

namespace Americana.Simulation;

public sealed partial class TownSimulation
{
    private enum CommutePhase { Waiting, Outbound, Working, Returning, Finished }
    private bool reconstructShifts = true;

    private sealed class Commute(double departure, ScheduleEntry shift, int workplace)
    {
        public readonly double Departure = departure;
        public readonly ScheduleEntry Shift = shift;
        public readonly int Workplace = workplace;
        public CommutePhase Phase;
        public AgentIntent? Intent;
        public int HomeBay = -1, WorkBay = -1;
    }

    private Commute? PlanCommute(ResidentIdentity person, ScheduleEntry shift)
    {
        if (person.Role != "walker" || person.VehicleId is not int vehicle ||
            cars[vehicle].Kind is not ("sedan" or "bicycle") || person.Appearance!.Category == "child")
            return null;

        var work = new Point(person.Workplace.X, person.Workplace.Z);
        var distance = work.Distance(new(person.Home.X, person.Home.Z));
        if (cars[vehicle].Kind == "sedan" && distance < 27) return null;
        var door = walks.Single(w => w.Entrance && w.Position.Distance(work) < .01);
        // Stagger the real walk to the curb, the ride and the final block on foot.
        var lead = (28 + distance / 2 + 14 * person.Personality.Punctuality) * TownHoursPerSecond;
        return new(Math.Max(5, shift.StartHour - lead), shift, door.Id);
    }

    private Point InitialParkingTarget(Car car) => homes[car.OwnerId].Commute is not null
        ? walks[homes[car.OwnerId].Door].Position : neighbors[car.OwnerId].Position;

    private void ReleaseCommute(IntelligenceWorld brain, int id, Commute trip)
    {
        if (ReferenceEquals(trip.Intent, brain.GetCurrentIntent(id))) brain.ReleaseDuty(id);
        trip.Intent = null;
        trip.Phase = CommutePhase.Finished;
    }

    // A workday owns the same vehicle for both legs. Keep the boarding decision
    // stable while walking past other destinations, even on a short last block.
    private void UpdateCommutes(IntelligenceWorld brain, double h, bool skipped)
    {
        reconstructShifts |= skipped;
        var placed = false;
        foreach (var car in cars)
        {
            var id = car.OwnerId;
            var home = homes[id];
            if (home.Commute is not { } trip) continue;
            var n = neighbors[id];
            if (skipped || h < 4 && !n.VehicleId.HasValue)
            {
                if (trip.Intent is not null) ReleaseCommute(brain, id, trip);
                trip.Phase = CommutePhase.Waiting;
            }
            if (trip.Phase == CommutePhase.Finished) continue;
            if (id >= population || car.Id >= traffic || car.Pending || car.Broken || IsRecoveryDuty(id) ||
                inspections.ContainsKey(id) || trip.Intent is not null && !ReferenceEquals(trip.Intent, brain.GetCurrentIntent(id)))
            {
                if (trip.Intent is not null) ReleaseCommute(brain, id, trip);
                continue;
            }
            if (n.VehicleId.HasValue || n.Crossing) continue;
            if (trip.Phase == CommutePhase.Waiting)
            {
                if (!dayCycle || h < trip.Departure ||
                    home.Phase != HomePhase.Away || duties.ContainsKey(id) || diners.ContainsKey(id) ||
                    !brain.CanAttend(id) || car.CurrentBay < 0 || car.Trip ||
                    n.VisitStage is not ("" or "inside")) continue;
                if (h > trip.Shift.StartHour + .75)
                {
                    if (reconstructShifts && h < trip.Shift.EndHour)
                        placed |= RestoreWorkParking(brain, n, car, trip);
                    continue;
                }
                // The earliest commuters have already walked from home at
                // launch. Let them board and merge using the normal rules.
                if (openingMorning && skipped)
                {
                    var curb = VehicleDoorStand(car);
                    if (WalkingBodyClear(curb, curb, cars.Where(c => !c.Pending && c != car)) &&
                        !neighbors.Take(population).Any(other => other != n && other.VisitStage != "inside" &&
                            other.Position.Distance(curb) < .7))
                    {
                        ResetJourney(n);
                        n.Position = curb;
                        n.Node = NearestWalkNode(curb);
                        n.Yaw = Math.Atan2(car.Position.X - curb.X, car.Position.Z - curb.Z);
                        placed = true;
                    }
                }
                trip.HomeBay = car.CurrentBay;
                trip.WorkBay = -1;
                trip.Phase = CommutePhase.Outbound;
                StartCommuteLeg(brain, n, car, trip);
            }
            else if (trip.Phase == CommutePhase.Working)
            {
                if (h < trip.Shift.EndHour) continue;
                trip.Phase = CommutePhase.Returning;
                StartCommuteLeg(brain, n, car, trip);
            }
            else if (trip.Intent is { WantsVehicle: false } leg)
            {
                var returning = trip.Phase == CommutePhase.Returning;
                var door = returning ? home.Door : trip.Workplace;
                if (n.VisitStage == "inside" && n.Node == door)
                {
                    if (returning)
                    {
                        ReleaseCommute(brain, id, trip);
                        // PlanHomes takes over a real arrival without another trip outside.
                        if (h >= 17)
                        {
                            home.Departure = h;
                            home.Phase = HomePhase.Returning;
                        }
                    }
                    else
                    {
                        trip.Phase = CommutePhase.Working;
                        brain.RecallSaturday(id, $"Arrived for work at {brain.Residents[id].Workplace.Name}.",
                            new(WorkObligation: -.5));
                    }
                }
                else if (!leg.Inside && n.VisitStage == "" && n.Position.Distance(walks[door].Position) < .4)
                {
                    trip.Intent = leg with { Travelling = false, Inside = true, Gesture = returning ? "settling" : "working",
                        Narrative = returning ? "Home after work." : $"Working at {brain.Residents[id].Workplace.Name}." };
                    brain.Assign(id, trip.Intent);
                }
            }
        }
        if (dayCycle) reconstructShifts = false;
        if (placed) RebuildSpatialIndex();
    }

    // A fresh afternoon or a jump past the morning needs parked workers for
    // the return journey. Leave every live journey and crossing intact.
    private bool RestoreWorkParking(IntelligenceWorld brain, Neighbor n, Car car, Commute trip)
    {
        if (n.Walking || n.Path.Count != 0 || n.WaitingCrossing >= 0 || !car.Parking ||
            car.Occupants.Count != 0 || car.TargetBay >= 0 || car.Boarding > 0 || car.AwaitingBay) return false;
        var work = walks[trip.Workplace].Position;
        var bay = parkingBays.Where(b => b.Position.Distance(work) <= 40 &&
                (b.Id == car.CurrentBay || SafeParkingSpace(car, b)))
            .MinBy(b => b.Position.Distance(work));
        if (bay is null) return false;
        if (bay.Id != car.CurrentBay) PlaceParkedVehicle(car, bay);
        ArriveDuringClockJump(n, trip.Workplace);
        n.AtWorkstation = true;
        trip.Phase = CommutePhase.Working;
        trip.WorkBay = car.CurrentBay;
        trip.Intent = new("work", $"Working at {brain.Residents[n.Id].Workplace.Name}.",
            work.X, work.Z, false, true, false, null, null, "shift-" + n.Id, "working", elapsed + 3600, []);
        brain.Assign(n.Id, trip.Intent);
        return true;
    }

    private void StartCommuteLeg(IntelligenceWorld brain, Neighbor n, Car car, Commute trip)
    {
        var returning = trip.Phase == CommutePhase.Returning;
        var target = walks[returning ? homes[n.Id].Door : trip.Workplace].Position;
        var ride = !returning || trip.WorkBay >= 0 && car.CurrentBay == trip.WorkBay;
        var mode = !ride ? "Walking" : car.Kind == "bicycle" ? "Cycling" : "Driving";
        var story = returning ? $"{mode} home after work." : $"{mode} to work at {brain.Residents[n.Id].Workplace.Name}.";
        n.CachedGoalDestination = null;
        n.GoalNode = -1;
        trip.Intent = new(returning ? "evening" : "work", story, target.X, target.Z, true, false,
            ride, ride ? car.Id : null, null, (returning ? "bed-" : "shift-") + n.Id, "walking", elapsed + 3600, []);
        brain.Assign(n.Id, trip.Intent);
    }

    private void LeaveCommuteVehicle(Neighbor n, Car car, AgentIntent intent)
    {
        if (homes[n.Id].Commute is not { } trip || !ReferenceEquals(trip.Intent, intent)) return;
        var outbound = trip.Phase == CommutePhase.Outbound;
        if (outbound && car.CurrentBay != trip.HomeBay) trip.WorkBay = car.CurrentBay;
        trip.Intent = intent with { WantsVehicle = false, VehicleId = null,
            Narrative = outbound ? $"Walking to {intelligence!.Residents[n.Id].Workplace.Name}." : "Walking home from the curb." };
        intelligence!.Assign(n.Id, trip.Intent);
    }
}
