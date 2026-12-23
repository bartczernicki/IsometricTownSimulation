using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Housing;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Residents;
using IsometricTownSimulation.Transportation.Roads;
using IsometricTownSimulation.Transportation.Vehicles;
using static IsometricTownSimulation.TownSimulation;

namespace IsometricTownSimulation.Transportation.Commuting;

/// <summary>
/// Plans trips between home and work and coordinates walking, driving, cycling, and vehicle retrieval.
/// </summary>
internal sealed class Commutes(TownSimulation town)
{
    private bool reconstructShifts = true;

    internal Commute? PlanCommute(ResidentIdentity person, ScheduleEntry shift)
    {
        if (person.Role != "walker" || person.VehicleId is not int vehicle ||
            town.Cars[vehicle].Kind is not ("sedan" or "bicycle") || person.Appearance!.Category == "child")
            return null;

        var work = new Point(person.Workplace.X, person.Workplace.Z);
        var distance = work.Distance(new(person.Home.X, person.Home.Z));
        if (town.Cars[vehicle].Kind == "sedan" && distance < 27) return null;
        var door = town.Walks.Single(w => w.Entrance && w.Position.Distance(work) < .01);
        // Stagger the real walk to the curb, the ride and the final block on foot.
        var lead = (28 + distance / 2 + 14 * person.Personality.Punctuality) * TownHoursPerSecond;
        return new(Math.Max(5, shift.StartHour - lead), shift, door.Id);
    }

    internal Point InitialParkingTarget(Car car) => town.Homes.Households[car.OwnerId].Commute is not null
        ? town.Walks[town.Homes.Households[car.OwnerId].Door].Position : town.Residents[car.OwnerId].Position;

    private static void AssignCommute(IntelligenceWorld brain, int id, Commute trip)
    {
        brain.Assign(id, trip.Intent!, trip, DecisionType.ScheduledObligation, new("Work commute",
            trip.Phase == CommutePhase.Returning ? "Return home after the shift." : "Travel to work and complete the assigned shift.",
            trip.Shift.StartHour, trip.Shift.EndHour));
    }

    private static void ReleaseCommute(IntelligenceWorld brain, int id, Commute trip, bool completed = false)
    {
        if (ReferenceEquals(trip.Intent, brain.GetCurrentIntent(id)))
            brain.ReleaseDuty(id, trip, completed ? DecisionOutcome.Completed : DecisionOutcome.Interrupted,
                completed ? "Arrived home after work." : "The commute was cut short.");
        trip.Intent = null;
        trip.Phase = CommutePhase.Finished;
    }

    // A workday owns the same vehicle for both legs. Keep the boarding decision
    // stable while walking past other destinations, even on a short last block.
    internal void Update(IntelligenceWorld brain, double h, bool skipped)
    {
        reconstructShifts |= skipped;
        var placed = false;
        foreach (var car in town.Cars)
        {
            var id = car.OwnerId;
            var home = town.Homes.Households[id];
            if (home.Commute is not { } trip) continue;
            var n = town.Residents[id];
            if (skipped || h < 4 && !n.VehicleId.HasValue)
            {
                if (trip.Intent is not null) ReleaseCommute(brain, id, trip);
                trip.Phase = CommutePhase.Waiting;
            }
            if (trip.Phase == CommutePhase.Finished) continue;
            if (id >= town.Population || car.Id >= town.Traffic || car.Pending || car.Broken || town.Recovery.IsRecoveryDuty(id) ||
                town.Events.IsInspecting(id) || trip.Intent is not null && !ReferenceEquals(trip.Intent, brain.GetCurrentIntent(id)))
            {
                if (trip.Intent is not null) ReleaseCommute(brain, id, trip);
                continue;
            }
            if (n.VehicleId.HasValue || n.Crossing) continue;
            if (trip.Phase == CommutePhase.Waiting)
            {
                if (!town.DayCycle || h < trip.Departure ||
                    home.Phase != HomePhase.Away || town.Schedule.HasDuty(id) || town.Scheduled.IsDining(id) ||
                    !brain.CanAttend(id, mandatory: true) || car.CurrentBay < 0 || car.Trip ||
                    n.VisitStage is not ("" or "inside")) continue;
                if (h > trip.Shift.StartHour + .75)
                {
                    if (reconstructShifts && h < trip.Shift.EndHour)
                        placed |= RestoreWorkParking(brain, n, car, trip);
                    continue;
                }
                // The earliest commuters have already walked from home at
                // launch. Let them board and merge using the normal rules.
                if (town.Homes.OpeningMorning && skipped)
                {
                    var curb = town.Society.VehicleDoorStand(car);
                    if (WalkDetours.WalkingBodyClear(curb, curb, town.Cars.Where(c => !c.Pending && c != car)) &&
                        !town.Residents.Take(town.Population).Any(other => other != n && other.VisitStage != "inside" &&
                            other.Position.Distance(curb) < .7))
                    {
                        Homes.ResetJourney(n);
                        n.Position = curb;
                        n.Node = town.WalkDetours.NearestWalkNode(curb);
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
                brain.EndDutyDecision(id, trip, DecisionOutcome.Completed, "The work shift ended.");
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
                        ReleaseCommute(brain, id, trip, completed: true);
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
                else if (!leg.Inside && n.VisitStage == "" && n.Position.Distance(town.Walks[door].Position) < .4)
                {
                    trip.Intent = leg with { Travelling = false, Inside = true, Gesture = returning ? "settling" : "working",
                        Narrative = returning ? "Home after work." : $"Working at {brain.Residents[id].Workplace.Name}." };
                    AssignCommute(brain, id, trip);
                }
            }
        }
        if (town.DayCycle) reconstructShifts = false;
        if (placed) town.Society.RebuildSpatialIndex();
    }

    // A fresh afternoon or a jump past the morning needs parked workers for
    // the return journey. Leave every live journey and crossing intact.
    private bool RestoreWorkParking(IntelligenceWorld brain, Resident n, Car car, Commute trip)
    {
        if (n.Walking || n.Path.Count != 0 || n.WaitingCrossing >= 0 || !car.Parking ||
            car.Occupants.Count != 0 || car.TargetBay >= 0 || car.Boarding > 0 || car.AwaitingBay) return false;
        var work = town.Walks[trip.Workplace].Position;
        var bay = town.Parking.Bays.Where(b => b.Position.Distance(work) <= 40 &&
                (b.Id == car.CurrentBay || town.Society.SafeParkingSpace(car, b)))
            .MinBy(b => b.Position.Distance(work));
        if (bay is null) return false;
        if (bay.Id != car.CurrentBay) town.Society.PlaceParkedVehicle(car, bay);
        town.Homes.ArriveDuringClockJump(n, trip.Workplace);
        n.AtWorkstation = true;
        trip.Phase = CommutePhase.Working;
        trip.WorkBay = car.CurrentBay;
        trip.Intent = new("work", $"Working at {brain.Residents[n.Id].Workplace.Name}.",
            work.X, work.Z, false, true, false, null, null, "shift-" + n.Id, "working", town.Elapsed + 3600, []);
        AssignCommute(brain, n.Id, trip);
        return true;
    }

    private void StartCommuteLeg(IntelligenceWorld brain, Resident n, Car car, Commute trip)
    {
        var returning = trip.Phase == CommutePhase.Returning;
        var target = town.Walks[returning ? town.Homes.Households[n.Id].Door : trip.Workplace].Position;
        var ride = !returning || trip.WorkBay >= 0 && car.CurrentBay == trip.WorkBay;
        var mode = !ride ? "Walking" : car.Kind == "bicycle" ? "Cycling" : "Driving";
        var story = returning ? $"{mode} home after work." : $"{mode} to work at {brain.Residents[n.Id].Workplace.Name}.";
        n.CachedGoalDestination = null;
        n.GoalNode = -1;
        trip.Intent = new(returning ? "evening" : "work", story, target.X, target.Z, true, false,
            ride, ride ? car.Id : null, null, (returning ? "bed-" : "shift-") + n.Id, "walking", town.Elapsed + 3600, []);
        AssignCommute(brain, n.Id, trip);
    }

    internal void LeaveCommuteVehicle(Resident n, Car car, AgentIntent intent)
    {
        if (town.Homes.Households[n.Id].Commute is not { } trip || !ReferenceEquals(trip.Intent, intent)) return;
        var outbound = trip.Phase == CommutePhase.Outbound;
        if (outbound && car.CurrentBay != trip.HomeBay) trip.WorkBay = car.CurrentBay;
        trip.Intent = intent with { WantsVehicle = false, VehicleId = null,
            Narrative = outbound ? $"Walking to {town.Brain.Residents[n.Id].Workplace.Name}." : "Walking home from the curb." };
        AssignCommute(town.Brain, n.Id, trip);
    }
}
