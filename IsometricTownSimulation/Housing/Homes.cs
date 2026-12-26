using IsometricTownSimulation.Activities;
using IsometricTownSimulation.Employment;
using IsometricTownSimulation.Events;
using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Residents;
using IsometricTownSimulation.Services.Fuel;
using IsometricTownSimulation.Services.Police;
using IsometricTownSimulation.Transportation;
using IsometricTownSimulation.Transportation.Roads;
using static IsometricTownSimulation.TownSimulation;

namespace IsometricTownSimulation.Housing;

/// <summary>
/// Assigns residents to homes and manages the daily cycle of returning, sleeping, waking, and leaving.
/// </summary>
internal sealed class Homes(TownSimulation town)
{
    private Household[] homes = [];
    private readonly List<(Point Position, double Yaw)> daytimePavement = [];
    private readonly int[,] balconyUsers = new int[9, 2];
    private double previousClock = double.NaN;
    private bool manualTimeChange;
    private bool openingMorning;

    internal IReadOnlyList<Household> Households => homes;
    internal double PreviousClock => previousClock;
    internal bool ManualTimeChange => manualTimeChange;
    internal bool OpeningMorning => openingMorning;
    internal int HomeDoor(int id) => homes[id].Door;
    internal bool IsAway(int id) => homes[id].Phase == HomePhase.Away;
    internal int HomeBuilding(int id) => homes[id].Building;
    internal bool AtHomeDoor(Resident n) => n.Node == homes[n.Id].Door;

    /// <summary>
    /// Compares the next school or work start with the resident’s usual return home,
    /// accounting for obligations that fall on the next day.
    /// </summary>
    /// <param name="id">Resident ID for the household and shift lookup.</param>
    /// <param name="hour">Current town time in decimal hours.</param>
    /// <returns>
    /// The earlier obligation and simulation seconds until it starts, or <see langword="null"/>
    /// when the day cycle is off or no household obligation applies.
    /// </returns>
    internal (string Name, double InSeconds)? NextObligation(int id, double hour)
    {
        if (!town.DayCycle || id >= homes.Length) return null;
        var home = homes[id];
        var child = town.Brain.Residents[id].Appearance?.Category == "child";
        var shift = home.Commute?.Shift.StartHour ?? (TownStaff.Roster.TryGetValue(id, out var job)
            ? job.Start : child ? 8 : double.PositiveInfinity);
        var attendance = town.Brain.Routines(id)[child ? RoutineKind.School : RoutineKind.Work];
        if (attendance == "absent") shift = double.PositiveInfinity;
        else if (attendance == "late") shift += IntelligenceWorld.LateHours;
        var untilShift = shift - hour;
        if (untilShift <= 0) untilShift += 24;
        var untilHome = home.Return - HouseholdHour(id, hour);
        if (untilHome <= 0) untilHome += 24;
        if (untilShift < untilHome) return (child ? "School" : "Work", untilShift / TownHoursPerSecond);
        return home.Return < 36 ? ("Return home", untilHome / TownHoursPerSecond) : null;
    }

    /// <summary>Marks the next schedule refresh as a clock change so it can reconstruct missed journeys.</summary>
    /// <param name="opening">Whether to apply the staggered departures used on the town’s first morning.</param>
    internal void BeginClockChange(bool opening = false)
    {
        openingMorning = opening;
        manualTimeChange = true;
    }

    internal void RecordClock(double currentHour)
    {
        previousClock = currentHour;
        manualTimeChange = false;
    }

    internal void ResetClock() => previousClock = double.NaN;

    /// <summary>Places an overnight routine on one continuous timeline starting at noon.</summary>
    /// <param name="h">Time of day in decimal hours from 0 up to 24, exclusive.</param>
    /// <returns>An hour in [12, 36), with morning hours assigned to the following day.</returns>
    internal static double EveningHour(double h) => h < 12 ? h + 24 : h;

    /// <summary>Shifts night workers’ schedules before mapping local time onto the household timeline.</summary>
    /// <param name="id">Resident ID used to select any shift offset.</param>
    /// <param name="h">Current town time in decimal hours.</param>
    /// <returns>The time to compare with the household’s return, bedtime, and morning departure.</returns>
    private static double HouseholdHour(int id, double h) => EveningHour(id switch
    {
        PoliceDispatch.NightOfficer => (h + 12) % 24,
        TownStaff.Publican => (h + 14) % 24,
        _ => h
    });

    /// <summary>
    /// Rebuilds household assignments and balcony availability. Derives return, sleep, and departure
    /// times from each resident’s traits, shift, commute, and expected walking time.
    /// </summary>
    /// <param name="brain">Decision model supplying resident identities, home addresses, schedules, and travel estimates.</param>
    internal void SetUpHomes(IntelligenceWorld brain)
    {
        foreach (var r in brain.Residents) brain.ReleaseDuty(r.Id);
        town.VenueVisits.SetUpVenues();
        homes = new Household[town.Residents.Count];
        if (daytimePavement.Count == 0)
        {
            foreach (var corner in town.Walks.Take(town.StreetCornerCount))
            foreach (var end in corner.Edges)
            {
                // Interior pavement edges only. Never start someone in a
                // crossing, parking bay, or the entrance to a building.
                if (end <= corner.Id || end >= town.StreetCornerCount || end / 4 == corner.Id / 4) continue;
                var delta = town.Walks[end].Position - corner.Position;
                for (var offset = 1.1; offset < delta.Length - .8; offset += 1.2)
                    daytimePavement.Add((corner.Position + delta.Normalized * offset, Math.Atan2(delta.X, delta.Z)));
            }
        }
        for (int building = 0; building < 9; building++)
            for (int index = 0; index < 2; index++) balconyUsers[building, index] = -1;
        foreach (var r in brain.Residents)
        {
            var p = r.Personality;
            var child = r.Appearance!.Category == "child";
            var work = brain.GetSchedule(r.Id).Single(s => s.Activity == "work");
            var door = town.Walks.Single(w => w.Entrance && w.Position == new Point(r.Home.X, r.Home.Z));
            // A little of the overnight crew remains on the streets. Most
            // people turn in at different times, after the end of their shift.
            var home = child ? 17.25 + 2 * p.Curiosity :
                Math.Max(work.EndHour + .15, 17.3 + 5.85 * p.Extraversion + .7 * p.Openness);
            if (!child && r.Id % 13 == 4) home = 23.35 + 2.1 * p.Extraversion;
            var bed = child ? 19.65 + 1.6 * p.Habit :
                Math.Max(home + .65 + p.Habit, 20.7 + 3.25 * p.Curiosity);
            var depart = child ? 6.8 + .9 * p.Punctuality :
                Math.Min(work.StartHour - .2, 5.15 + 3.1 * p.Habit);
            var commute = town.Commutes.PlanCommute(r, work);
            if (commute is { Departure: < 10 }) depart = commute.Departure;
            else if (child || r.Role == "walker" && !TownStaff.Roster.ContainsKey(r.Id) && work.StartHour < 12)
            {
                var n = town.Resident(r.Id);
                var target = child ? DailySchedule.SchoolGate : new Point(r.Workplace.X, r.Workplace.Z);
                var walk = brain.Travel!.Walk(door.Position, target, child ? n.BriskPace : n.Pace);
                var latest = (child ? 8 : work.StartHour) - (walk + TravelTimeEstimator.ArrivalBuffer) * TownHoursPerSecond;
                depart = Math.Min(depart, Math.Max(child ? 7 : 5, latest));
            }
            var rise = Math.Max(4.4, depart - .35 - .65 * p.Openness);
            if (r.Id == PoliceDispatch.NightOfficer)
            {
                // His 07:00–19:00 rest period uses the same household routine,
                // twelve hours out of phase with the daytime officers.
                home = 19.1; bed = 20; rise = 5; depart = 5.5;
            }
            else if (r.Id == TownStaff.Publican)
            {
                // The owner's 3:30 AM close falls at 17:30 on his household clock.
                home = 17.5; bed = 18.25; rise = 3; depart = 5;
            }
            else if (TownStaff.Roster.TryGetValue(r.Id, out var shift))
            {
                home = r.Id == TownStaff.Carrier ? 16 : 19;
                bed = 21.5; depart = shift.Leave; rise = depart - .5;
            }
            else if (!child && r.Id % 67 == 19) home = 36;
            // Give a fresh town a staggered first wave from the actual homes.
            // Early workers are already on shift. Drivers and cyclists leave
            // first to allow time to reach their vehicles and find parking.
            var firstLeave = depart;
            if (!child && r.Role == "walker" && !TownStaff.Roster.ContainsKey(r.Id) &&
                (commute?.Departure ?? work.StartHour) > StartHour - .75)
            {
                var minutes = commute is null ? 2 + 52 * p.Habit : 1 + 17 * (1 - p.Punctuality);
                firstLeave = Math.Max(depart, StartHour + minutes * TownHoursPerSecond);
            }
            homes[r.Id] = new()
            {
                Door = door.Id, Building = r.HomePlaceId[^1] - '0', Return = home,
                Bed = bed, Rise = 24 + rise, Leave = 24 + depart, FirstLeave = 24 + firstLeave, Commute = commute
            };
        }
        previousClock = double.NaN;
        manualTimeChange = false;
    }

    internal string DoorAction(Resident person, int door, bool entering)
    {
        if (town.Autonomous && door == town.Police.Door)
            return entering ? "Entering the police station" : "Leaving the police station";
        if (town.Autonomous && door == homes[person.Id].Door)
            return entering ? "Arriving home" : "Leaving home";
        return entering ? "Entering the shop" : "Leaving the shop";
    }

    /// <summary>
    /// Chooses the indoor activity description from the current doorway, assignment, and sleep progress.
    /// </summary>
    /// <param name="n">Resident inside the building.</param>
    /// <param name="intent">Planned activity and gesture, including whether the resident is ready to leave.</param>
    /// <returns>Text describing the resident’s current indoor state.</returns>
    internal string InsideStory(Resident n, AgentIntent intent)
    {
        if (n.Node == town.Police.Door) return intent.Narrative;
        if (n.Node == homes[n.Id].Door)
        {
            if (intent.Activity == "evening" && intent.Inside) return intent.Narrative;
            if (intent.Gesture == "sleeping" && intent.ActionProgress is > .12 and < .94)
                return "Asleep at home with the lights out.";
            return intent.Inside ? "Resting at home" : "Getting ready to head out";
        }
        if (intent.Inside && intent.Activity is "moviegoer" or "daypost" or "shopkeeper") return intent.Narrative;
        if (intent.Inside && intent.Activity == "pupil") return "Attending Saturday summer classes.";
        return "Inside the shop";
    }

    /// <summary>Frees a reserved railing and delays the resident’s next balcony visit.</summary>
    /// <param name="id">Resident whose household may hold a balcony position.</param>
    private void LeaveBalcony(int id)
    {
        var home = homes[id];
        if (home.Rail < 0) return;
        balconyUsers[home.Building, home.Rail] = -1;
        home.Rail = -1;
        home.NextOutside = town.Elapsed + 45 + id % 23;
    }

    /// <summary>Releases the home assignment and any balcony place, then marks the resident as away.</summary>
    /// <param name="brain">Decision model that records the outcome of the home routine.</param>
    /// <param name="id">Resident whose stay is ending.</param>
    /// <param name="completed">True when the routine ran to its scheduled end. Missing the door still counts as abandonment.</param>
    internal void EndStay(IntelligenceWorld brain, int id, bool completed = false)
    {
        var home = homes[id];
        if (home.Phase == HomePhase.Away) return;
        if (!home.Hangover || brain.GetCurrentIntent(id).Activity == "evening")
        {
            if (!completed)
                brain.ReleaseDuty(id, home, DecisionOutcome.Interrupted, "The home routine was cut short.");
            else if (home.AtDoor)
                brain.ReleaseDuty(id, home, DecisionOutcome.Completed, "The resident finished resting at home.");
            else
                brain.ReleaseDuty(id, home, DecisionOutcome.Abandoned, "It was time to leave before the resident reached home.");
        }
        LeaveBalcony(id);
        home.Phase = HomePhase.Away;
        home.AtDoor = false;
        home.Hangover = false;
    }

    /// <summary>
    /// Looks for a clear sidewalk position after a clock jump skips a departure.
    /// Keeps children near school and leaves the resident in place if no spot is clear.
    /// </summary>
    /// <param name="brain">Decision model to resume at the chosen position.</param>
    /// <param name="n">Resident whose previous journey is cleared on successful placement.</param>
    internal void ResumeDayOut(IntelligenceWorld brain, Resident n)
    {
        var child = brain.Residents[n.Id].Appearance!.Category == "child";
        var start = (n.Id * 379 + homes[n.Id].Door * 31) % daytimePavement.Count;
        for (int i = 0; i < daytimePavement.Count; i++)
        {
            var (point, yaw) = daytimePavement[(start + i) % daytimePavement.Count];
            if (child && point.Distance(DailySchedule.SchoolGate) > 49 || !town.SceneGeometry.WalkingPositionClear(point)) continue;
            if (town.Residents.Any(r => r != n && r.Id < town.Population && r.VisitStage != "inside" &&
                r.Position.Distance(point) < .85) || !WalkDetours.WalkingBodyClear(point, point, town.Cars.Where(c => !c.Pending))) continue;
            ResetJourney(n);
            n.VisitStage = "";
            n.Position = point;
            n.Node = town.WalkDetours.NearestWalkNode(point);
            n.Yaw = yaw;
            n.State = "Out for the day";
            brain.ResumeFromPavement(n.Id, point.X, point.Z, n.State);
            return;
        }
    }

    /// <summary>
    /// Releases residents whose rest period has ended and reconstructs missed departures
    /// after clock changes. The first morning uses staggered departure times.
    /// </summary>
    /// <param name="brain">Decision model tracking household assignments and competing duties.</param>
    /// <param name="h">Current town time in decimal hours.</param>
    /// <param name="skipped">Whether the clock jumped past part of the normal household routine.</param>
    internal void WakeHouseholds(IntelligenceWorld brain, double h, bool skipped)
    {
        if (h >= 9) openingMorning = false;
        for (var id = 0; id < homes.Length; id++)
        {
            var now = HouseholdHour(id, h);
            var home = homes[id];
            if (home.Hangover)
            {
                if (!skipped && h < 12 && id < town.Population && brain.GetCurrentIntent(id).Activity == "evening") continue;
                EndStay(brain, id, completed: !skipped && h >= 12 && id < town.Population);
            }
            var leave = openingMorning ? home.FirstLeave : home.Leave;
            if (skipped || id >= town.Population || now < home.Return || now >= leave) home.FinishCrossing = false;
            if (home.Phase == HomePhase.Away) continue;
            if (id >= town.Population || now >= leave || now < (town.DayCycle ? home.Departure : home.Return) || !brain.Assigned(id))
            {
                EndStay(brain, id, completed: !skipped && id < town.Population && (now >= leave || now < home.Departure));
                var n = town.Residents[id];
                if (skipped && id < town.Population && n.Node == home.Door && n.VisitStage == "inside" &&
                    !n.VehicleId.HasValue && !town.Schedule.HasDuty(id) && brain.CanGoHome(id, false))
                    ResumeDayOut(brain, n);
            }
        }
    }

    /// <summary>
    /// Reconstructs a completed journey by placing the resident just inside the doorway.
    /// Callers check that live vehicle trips and crossings can continue uninterrupted.
    /// </summary>
    /// <param name="n">Resident whose walking state will be reset.</param>
    /// <param name="door">Walking node ID of the destination entrance.</param>
    internal void ArriveDuringClockJump(Resident n, int door)
    {
        var place = town.Walks[door];
        ResetJourney(n);
        n.VisitStage = "inside";
        n.Aisle = 1;
        n.AtWorkstation = false;
        n.Position = place.Position - place.Outward * 1.15;
        n.Node = door;
    }

    /// <summary>
    /// Clears a resident’s route, detours, waiting timers, and cached goal, then increments
    /// the revision so the renderer can recognize a position change.
    /// </summary>
    /// <param name="n">Resident about to be placed at a new starting position.</param>
    internal static void ResetJourney(Resident n)
    {
        n.Path = ArraySegment<int>.Empty;
        n.Detour.Clear();
        n.DetourGoal = n.CourtesyPoint = n.CachedGoalDestination = null;
        n.Seat = null;
        n.WaitingCrossing = -1;
        n.GoalNode = -1;
        n.Walking = false;
        n.Wait = n.ActionProgress = 0;
        n.Revision++;
    }

    /// <summary>
    /// Schedules trips home early enough for the expected journey and updates evening and morning routines.
    /// A resident caught in a crossing finishes it before a skipped journey is applied.
    /// </summary>
    /// <param name="brain">Decision model used to check competing plans, estimate travel, and assign home activities.</param>
    /// <param name="h">Current time of day in decimal town hours.</param>
    /// <param name="wet">Whether rain prevents balcony visits.</param>
    /// <param name="skipped">Whether an explicit clock change may have skipped a trip home.</param>
    /// <param name="firstNewResident">First newly enabled resident ID, or the population count if nobody joined.</param>
    internal void PlanHomes(IntelligenceWorld brain, double h, bool wet, bool skipped, int firstNewResident)
    {
        for (int id = 0; id < town.Population; id++)
        {
            var now = HouseholdHour(id, h);
            if (now < (id == TownStaff.Carrier ? 16 : 17) || now >= 33 || town.Police.IsPoliceDuty(id)) continue;
            var home = homes[id];
            var n = town.Residents[id];
            var deadline = true;
            if (home.Phase == HomePhase.Away)
            {
                // On a moving clock a cross-town walk can take several town
                // hours. Set off in time to arrive for supper or bedtime.
                var travelHours = Math.Min(4.4, (brain.Travel!.Homeward(n, home.Door)
                    + TravelTimeEstimator.ArrivalBuffer) * TownHoursPerSecond);
                home.Departure = town.DayCycle && home.Return < 36 && id is not (TownStaff.Publican or TownStaff.Carrier)
                    ? Math.Max(17.1, home.Return - travelHours) : home.Return;
                // Return is the preferred time for supper. Leave enough time for bed even if
                // an important appointment is still under way when supper approaches.
                deadline = !town.DayCycle || now + travelHours >= home.Bed;
            }
            var deferred = home.FinishCrossing;
            home.FinishCrossing = false;
            if (home.Hangover || now < home.Departure || now >= (openingMorning ? home.FirstLeave : home.Leave) ||
                town.Schedule.HasDuty(id) || n.VehicleId.HasValue ||
                town.Scheduled.Meals.MealWindow(h, 18) && town.Scheduled.IsDining(id) ||
                town.Events.IsInspecting(id) || town.Recovery.IsRecoveryDuty(id) || id == FuelService.Mechanic && town.Fuel.VehicleId >= 0) continue;
            var missedJourney = deferred || (skipped || id >= firstNewResident) && now - home.Return > .35;
            // A manual jump may find a walker halfway across a street. Keep
            // the crossing occupied until they reach the curb, then account
            // for the skipped part of the journey exactly once.
            // An alarm may have started during the crossing. Never complete
            // the skipped journey inside an apartment still under evacuation.
            if (n.Crossing || deferred && town.Events.Incidents.Fire.Current is { ClearAt: < 0 } fire &&
                fire.Building == home.Building)
            {
                home.FinishCrossing = missedJourney;
                continue;
            }
            if (home.Phase == HomePhase.Away && !brain.CanGoHome(id, missedJourney, deadline || missedJourney)) continue;
            if (home.Phase == HomePhase.Away)
            {
                n.CachedGoalDestination = null;
                n.GoalNode = -1;
            }
            var door = town.Walks[home.Door].Position;
            var arrived = n.Node == home.Door && n.VisitStage == "inside";
            if (missedJourney && !arrived)
            {
                ArriveDuringClockJump(n, home.Door);
                arrived = true;
            }
            var atDoor = arrived || n.Node == home.Door && (n.VisitStage == "entering" || n.Position.Distance(door) < .35);
            var phase = HomePhase.Returning;
            if (arrived)
            {
                // Wake the first hour's households together at startup, leaving
                // later sleepers and departure times on their usual schedules.
                var wakingAtStart = openingMorning && home.Rise <= HouseholdHour(id, StartHour) + 1;
                if (wakingAtStart || now >= home.Rise) phase = HomePhase.Waking;
                else if (now >= home.Bed)
                {
                    // Somebody just through the door switches on the light to
                    // put things away before turning it out for the night.
                    var settling = !skipped && !deferred && (home.Phase is HomePhase.Returning or HomePhase.Away ||
                        home.Phase == HomePhase.Settling && town.Elapsed - home.Changed < 4 + id % 6);
                    phase = settling ? HomePhase.Settling : HomePhase.Asleep;
                }
                else phase = HomePhase.Reading;

                if (phase == HomePhase.Reading && home.Building >= 3 && !wet && h is >= 17 and < 23 &&
                    town.Elapsed >= home.NextOutside && brain.Residents[id].Appearance!.Category != "child")
                {
                    if (home.Rail >= 0 && town.Elapsed - home.Changed >= 30 + id % 21) LeaveBalcony(id);
                    else
                    {
                        if (home.Rail < 0)
                        {
                            for (int index = 0; index < 2; index++)
                                if (balconyUsers[home.Building, index] == -1)
                                {
                                    balconyUsers[home.Building, index] = id;
                                    home.Rail = index;
                                    break;
                                }
                        }
                        if (home.Rail >= 0) phase = HomePhase.Balcony;
                    }
                }
            }
            if (phase == home.Phase && home.AtDoor == atDoor) continue;
            SetHouseholdPhase(brain, id, phase, atDoor);
        }
    }

    /// <summary>
    /// Transfers a severe late-night walk to a recovery stay when the resident gets home before noon.
    /// </summary>
    /// <param name="brain">Decision model that completes the walk and assigns sleep.</param>
    /// <param name="appointment">Walk-home appointment with the patron’s recovery state.</param>
    /// <param name="h">Current time of day in decimal town hours.</param>
    /// <returns>True if recovery at home took over the assignment.</returns>
    internal bool SleepOffHangover(IntelligenceWorld brain, Appointment appointment, double h)
    {
        var id = appointment.Actor;
        var home = homes[id];
        if (appointment.WalkHome is not { Severe: true, PastNoon: false } || h >= 12 || id >= town.Population ||
            town.Residents[id].Node != home.Door || town.Residents[id].VisitStage != "inside") return false;
        brain.EndDutyDecision(id, appointment, DecisionOutcome.Completed, "Arrived home after walking from the bar.");
        home.Hangover = true;
        SetHouseholdPhase(brain, id, HomePhase.Asleep, atDoor: true);
        return true;
    }

    /// <summary>
    /// Updates the household state and publishes the matching intent, converting night workers’
    /// shifted schedules back to town time for the decision history.
    /// </summary>
    /// <param name="brain">Decision model receiving the home assignment.</param>
    /// <param name="id">Resident ID and index of the household.</param>
    /// <param name="phase">New stage of the resident’s home routine.</param>
    /// <param name="atDoor">Whether the resident has reached the home entrance or is already inside.</param>
    private void SetHouseholdPhase(IntelligenceWorld brain, int id, HomePhase phase, bool atDoor)
    {
        var home = homes[id];
        if (phase != HomePhase.Balcony) LeaveBalcony(id);
        home.Phase = phase;
        home.AtDoor = atDoor;
        home.Changed = town.Elapsed;
        var (story, gesture) = phase switch
        {
            HomePhase.Balcony => ("Taking the evening air on the balcony.", "balcony"),
            HomePhase.Asleep when home.Hangover => ("Sleeping off a hangover at home until noon.", "sleeping"),
            HomePhase.Asleep => ("Asleep at home with the lights out.", "sleeping"),
            HomePhase.Waking => (brain.AtHome(id, true) switch
            {
                "breakfast" => "Eating a full breakfast before leaving home.",
                "prepare" => "Getting organized for the day.",
                _ => "Resting a few more minutes before leaving home."
            }, "waking"),
            HomePhase.Settling => ("Hanging up a coat and getting ready for bed.", "settling"),
            HomePhase.Reading => (brain.AtHome(id, false) switch
            {
                "read" => "Reading by the window before bed.",
                "radio" => "Listening to the radio at home.",
                _ => "Enjoying a quiet evening at home."
            }, "relaxing"),
            _ => ("Heading home for the evening.", "walking")
        };
        var door = town.Walks[home.Door].Position;
        // Convert the shifted routines of night workers back to the public town clock.
        var offset = id switch { PoliceDispatch.NightOfficer => 12, TownStaff.Publican => 10, _ => 0 };
        brain.Assign(id, new("evening", story, door.X, door.Z, !atDoor, atDoor,
            false, null, null, "bed-" + id, gesture, town.Elapsed + 3600, [], phase == HomePhase.Asleep ? .5 : 0),
            home, home.Hangover ? DecisionType.ReactiveDecision : DecisionType.ScheduledObligation,
            home.Hangover ? new("Recovery at home", "Rest until noon after an unsteady walk home.") :
                new("Home routine", "The home schedule sets when to return, rest and leave again.",
                    (home.Return + offset) % 24, ((openingMorning ? home.FirstLeave : home.Leave) + offset) % 24));
    }

    /// <summary>Resolves a balcony occupant’s position and animation for a dry evening.</summary>
    /// <param name="n">Resident to check against the household’s reserved railing.</param>
    /// <returns>The balcony pose, or <see langword="null"/> when the resident cannot be shown outside.</returns>
    internal ActivityPose? BalconyPose(Resident n)
    {
        var home = homes[n.Id];
        if (home.Rail < 0 || n.VisitStage != "inside" || n.Node != home.Door || town.Schedule.Wet ||
            town.ClockHour is < 17 or >= 23) return null;
        var door = town.Walks[n.Node];
        var feet = door.Position + door.Outward * .92;
        return new($"home-{home.Building}/{home.Rail}", "balcony", feet.X, feet.Z,
            Math.Atan2(door.Outward.X, door.Outward.Z), (town.Elapsed - home.Changed) % 12 / 12);
    }

    /// <summary>Adds visitable balcony scenes for active residents who are visible outside.</summary>
    /// <param name="items">List to extend with the current balcony scenes.</param>
    internal void BalconyMoments(List<LiveMoment> items)
    {
        for (int building = 3; building < 9; building++)
        for (int index = 0; index < 2; index++)
        {
            var id = balconyUsers[building, index];
            if (id < 0 || id >= town.Population || BalconyPose(town.Residents[id]) is not { } pose) continue;
            items.Add(new($"balcony/{id}/{homes[id].Changed:R}", "balcony", "Evening on the balcony",
                pose.X, pose.Z, Person: id));
        }
    }
}
