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
internal sealed partial class Commutes(TownSimulation town)
{
    private bool reconstructShifts = true;

    /// <summary>
    /// Plans a vehicle commute and sets a departure time from the shift start,
    /// home-to-work distance and resident's punctuality, with a 5 AM lower bound.
    /// </summary>
    /// <param name="person">The resident whose role, age group, vehicle and addresses determine eligibility.</param>
    /// <param name="shift">The work interval that anchors both legs of the commute.</param>
    /// <returns>The round-trip plan, or <see langword="null"/> if the resident does not qualify for a vehicle commute.</returns>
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

    /// <summary>Chooses the reference point for placing an owner's vehicle at startup.</summary>
    /// <param name="car">The vehicle being parked.</param>
    /// <returns>The home entrance for a commuter or the owner's current position otherwise.</returns>
    internal Point InitialParkingTarget(Car car) => town.Homes.Households[car.OwnerId].Commute is not null
        ? town.Walks[town.Homes.Households[car.OwnerId].Door].Position : town.Residents[car.OwnerId].Position;

    /// <summary>Registers the current leg or work shift as a scheduled obligation owned by the commute.</summary>
    /// <param name="brain">The decision system that tracks the obligation.</param>
    /// <param name="id">The commuting resident's ID.</param>
    /// <param name="trip">The commute with its current intent already set.</param>
    private static void AssignCommute(IntelligenceWorld brain, int id, Commute trip)
    {
        brain.Assign(id, trip.Intent!, trip, DecisionType.ScheduledObligation, new("Work commute",
            trip.Phase == CommutePhase.Returning ? "Return home after the shift." : "Travel to work and complete the assigned shift.",
            trip.Shift.StartHour, trip.Shift.EndHour));
    }

    /// <summary>Finishes a commute and releases the duty only if the resident still follows its intent.</summary>
    /// <param name="brain">The decision system holding the resident's current intent.</param>
    /// <param name="id">The commuting resident's ID.</param>
    /// <param name="trip">The commute whose intent is cleared.</param>
    /// <param name="completed"><see langword="true"/> for an arrival home or <see langword="false"/> for an interruption.</param>
    private static void ReleaseCommute(IntelligenceWorld brain, int id, Commute trip, bool completed = false)
    {
        if (ReferenceEquals(trip.Intent, brain.GetCurrentIntent(id)))
            brain.ReleaseDuty(id, trip, completed ? DecisionOutcome.Completed : DecisionOutcome.Interrupted,
                completed ? "Arrived home after work." : "The commute was cut short.");
        trip.Intent = null;
        trip.Phase = CommutePhase.Finished;
    }

    /// <summary>
    /// Advances commuters through departure, work, and the return home using the same vehicle for both legs.
    /// Rebuilds the spatial index when a clock change places commuters at a curb or workplace.
    /// </summary>
    /// <param name="brain">The decision system that grants and releases work duties.</param>
    /// <param name="h">The current town hour, including its fractional part.</param>
    /// <param name="skipped"><see langword="true"/> to reset commute phases and reconstruct shifts after a clock jump.</param>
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
            if (skipped) trip.RebuildAfterSeek = !town.Homes.OpeningMorning;
            if (trip.Phase == CommutePhase.Finished && !trip.RebuildAfterSeek && h >= 4) continue;
            if (id >= town.Population || car.Id >= town.Traffic || car.Pending || car.Broken || town.Recovery.IsRecoveryDuty(id) ||
                town.Events.IsInspecting(id) || trip.Intent is not null && !ReferenceEquals(trip.Intent, brain.GetCurrentIntent(id)))
            {
                if (trip.Intent is not null) ReleaseCommute(brain, id, trip);
                if (trip.RebuildAfterSeek || h < 4) trip.Phase = CommutePhase.Waiting;
                trip.RebuildAfterSeek = false;
                continue;
            }
            // Live crossings, passengers and cars in a maneuver retain their
            // reservations and intent until the owner is clear.
            if (n.VehicleId.HasValue || n.Crossing) continue;
            var rebuild = trip.RebuildAfterSeek;
            if (rebuild)
            {
                if (!car.Parking || car.CurrentBay < 0 || car.Trip || car.Occupants.Count != 0 ||
                    car.TargetBay >= 0 || car.AwaitingBay) continue;
                trip.RebuildAfterSeek = false;
                car.Boarding = 0;
                // An outbound journey and its shift are one duty. A long
                // slider drag must not interrupt and reissue it every tick.
                var onShift = h >= trip.Shift.StartHour + trip.DelayHours && h < trip.Shift.EndHour;
                if (trip.Phase == CommutePhase.Outbound && h >= trip.Departure + trip.DelayHours && h < trip.Shift.EndHour)
                {
                    if (onShift) placed |= RestoreWorkParking(brain, n, car, trip);
                    continue;
                }
                // A jump just beyond closing still leaves time for the ride
                // home. Use the same travel allowance as the morning leg.
                var headingHome = h >= trip.Shift.EndHour &&
                    h < trip.Shift.EndHour + (trip.Shift.StartHour - trip.Departure);
                if ((trip.Phase == CommutePhase.Working && onShift) ||
                    (headingHome && trip.Phase is CommutePhase.Working or CommutePhase.Returning)) rebuild = false;
            }
            if (rebuild || h < 4)
            {
                if (trip.Intent is not null) ReleaseCommute(brain, id, trip);
                trip.Phase = CommutePhase.Waiting;
                trip.DelayHours = trip.BreakUntil = 0;
                if (rebuild && (h < trip.Departure || h >= trip.Shift.EndHour))
                {
                    PlaceNear(car, home.Door);
                    if (n.VisitStage == "inside" && n.Node == trip.Workplace && !brain.Assigned(id) &&
                        !town.Schedule.HasDuty(id)) town.Homes.ResumeDayOut(brain, n);
                    placed = true;
                    continue;
                }
            }
            if (trip.Phase == CommutePhase.Waiting)
            {
                if ((!town.DayCycle && !rebuild) || h < trip.Departure || h >= trip.Shift.EndHour ||
                    home.Phase != HomePhase.Away || town.Schedule.HasDuty(id) || town.Scheduled.IsDining(id) ||
                    !brain.CanAttend(id, mandatory: true) || car.CurrentBay < 0 || car.Trip ||
                    (!rebuild && n.VisitStage is not ("" or "inside"))) continue;
                // A prior commitment can outlast the departure window. Don't issue
                // an attendance decision that this controller can no longer honor.
                if (!rebuild && !reconstructShifts && h > trip.Shift.StartHour + .75 &&
                    brain.Routines(id)[RoutineKind.Work] is null) continue;
                var ready = ReadyForWork(brain, n, trip, h);
                var starts = trip.Shift.StartHour + trip.DelayHours;
                if (rebuild && (!ready || h < starts))
                {
                    // On rewind the owner may still be at work. Start the
                    // outbound walk from the house where the vehicle is parked.
                    PlaceNear(car, home.Door);
                    if (ready || n.Node == trip.Workplace && n.VisitStage == "inside")
                        town.Homes.ArriveDuringClockJump(n, home.Door);
                    placed = true;
                }
                if (!ready) continue;
                if ((rebuild && h >= starts) || h > starts + .75)
                {
                    if (rebuild || reconstructShifts)
                        placed |= RestoreWorkParking(brain, n, car, trip);
                    continue;
                }
                // The earliest commuters have already walked from home at
                // launch. Let them board and merge using the normal rules.
                if (town.Homes.OpeningMorning && skipped)
                {
                    var curb = town.Society.VehicleDoorStand(car);
                    if (town.SceneGeometry.WalkingPositionClear(curb) &&
                        WalkDetours.WalkingBodyClear(curb, curb, town.Cars.Where(c => !c.Pending && c != car)) &&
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
                if (h < trip.Shift.EndHour)
                {
                    WorkBreak(brain, n, trip, h);
                    continue;
                }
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

    /// <summary>
    /// Reconstructs a missed commute by placing a worker at work with parking for the return trip.
    /// Leaves active trips and crossings intact.
    /// </summary>
    /// <param name="brain">The decision system that receives the reconstructed work duty.</param>
    /// <param name="n">The resident whose shift is already underway.</param>
    /// <param name="car">The resident's parked vehicle.</param>
    /// <param name="trip">The commute to resume in the working phase.</param>
    /// <returns><see langword="true"/> if the commuter and vehicle were placed successfully.</returns>
    private bool RestoreWorkParking(IntelligenceWorld brain, Resident n, Car car, Commute trip)
    {
        if (!car.Parking ||
            car.Occupants.Count != 0 || car.TargetBay >= 0 || car.Boarding > 0 || car.AwaitingBay) return false;
        var work = town.Walks[trip.Workplace].Position;
        // With no legal space near the workplace the worker went on foot.
        // Keep the original bay so the same vehicle is available at home.
        if (trip.Phase != CommutePhase.Outbound) trip.HomeBay = car.CurrentBay;
        trip.WorkBay = PlaceNear(car, trip.Workplace) ? car.CurrentBay : -1;
        town.Homes.ArriveDuringClockJump(n, trip.Workplace);
        n.AtWorkstation = true;
        trip.Phase = CommutePhase.Working;
        trip.Intent = new("work", $"Working at {brain.Residents[n.Id].Workplace.Name}.",
            work.X, work.Z, false, true, false, null, null, "shift-" + n.Id, "working", town.Elapsed + 3600, []);
        AssignCommute(brain, n.Id, trip);
        return true;
    }

    /// <summary>Uses the nearest safe bay or leaves the current reservation untouched if none is available.</summary>
    private bool PlaceNear(Car car, int door)
    {
        var destination = town.Walks[door].Position;
        var bay = town.Parking.Bays.Where(b => b.Position.Distance(destination) <= 40)
            .OrderBy(b => b.Position.Distance(destination))
            .FirstOrDefault(b => b.Id == car.CurrentBay || town.Society.SafeParkingSpace(car, b));
        if (bay is null) return false;
        if (bay.Id != car.CurrentBay) town.Society.PlaceParkedVehicle(car, bay);
        return true;
    }

    /// <summary>
    /// Resets the resident's walking goal and assigns travel to work or home.
    /// A returning commuter walks if the vehicle is no longer in the recorded work bay.
    /// </summary>
    /// <param name="brain">The decision system receiving the travel intent.</param>
    /// <param name="n">The resident starting the leg.</param>
    /// <param name="car">The vehicle assigned to the commute.</param>
    /// <param name="trip">The commute whose phase determines the destination.</param>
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

    /// <summary>Switches a matching commute to its last walk and records where the outbound vehicle was left.</summary>
    /// <param name="n">The commuter leaving the vehicle.</param>
    /// <param name="car">The vehicle at the end of the ride.</param>
    /// <param name="intent">The travel intent to match against the current commute before changing it.</param>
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
