using IsometricTownSimulation.Activities;
using IsometricTownSimulation.Events.Random;
using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Housing;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Layouts;
using IsometricTownSimulation.Residents;
using IsometricTownSimulation.Transportation.Parking;
using IsometricTownSimulation.Transportation.Recovery;
using IsometricTownSimulation.Transportation.Roads;
using IsometricTownSimulation.Transportation.Vehicles;
using static IsometricTownSimulation.TownSimulation;

namespace IsometricTownSimulation.Services.Police;

/// <summary>
/// Manages officer shifts, patrols, emergency responses, arrests, and the return to the station.
/// </summary>
internal sealed class PoliceDispatch(TownSimulation town)
{
    internal const int Wagon = 1;
    internal const int BeatOfficer = 12;
    internal const int DeskOfficer = 3, NightOfficer = 14;
    internal static IReadOnlyList<int> Officers { get; } = [DeskOfficer, BeatOfficer, NightOfficer];
    private static readonly Point[] Beat = [new(14.9, 14.9), new(-14.9, 14.9), new(-14.9, -14.9), new(14.9, -14.9)];
    private int policeBase, policeDoor, beatStop;
    private Point Desk => town.Walks[policeDoor].Position;
    private bool DayShift => town.ClockHour is >= 7 and < 19;
    // Leave early enough for signal queues and the walk from the curb.
    private bool ClosingPatrol => town.ClockHour is >= 21 or < 2.5;
    internal bool PoliceResponding => Run?.Incident is not null;
    internal string WagonStatus => Run == null ? "Police wagon · on call at the station" :
        PoliceResponding ? "Police wagon · responding to a call" : "Police wagon · closing patrol";
    private PoliceRun? waitingFight;
    private readonly HashSet<int> releasing = [];
    private static readonly DecisionTrigger DayDuty = new("Day shift", "Staff the police station and patrol the town green.", 7, 19);
    private static readonly DecisionTrigger NightDuty = new("Night shift", "Staff the police station and patrol at closing time.", 19, 7);
    private static readonly DecisionTrigger Custody = new("Police custody", "Serve the term imposed at booking and leave the station on release.",
        Eligibility: "Booked at the station");

    internal int BaseBay => policeBase;
    internal int Door => policeDoor;
    internal PoliceRun? Run { get; set; }
    internal PoliceRun? WaitingFight => waitingFight;

    /// <summary>
    /// Locates the pedestrian entrance to the station and chooses a home bay for the wagon,
    /// favoring approaches that avoid road crossings.
    /// </summary>
    internal void SetUpPolice()
    {
        var site = town.Brain.Site("police");
        policeDoor = town.Walks.Single(w => w.Entrance && w.Position.Distance(new(site.X, site.Z)) < .01).Id;
        policeBase = town.Parking.Bays.Where(b => !b.IsService && !b.IsBicycle && !b.IsTowStand)
            .MinBy(b => PoliceDistance(b, Desk))!.Id;
    }

    /// <summary>
    /// Scores a bay by the walk from its boarding point to the scene, penalizing road crossings.
    /// </summary>
    /// <param name="bay">The candidate wagon bay.</param>
    /// <param name="scene">The destination the officer will approach on foot.</param>
    /// <returns>The walking distance plus a penalty of 30 distance units for crossing a road.</returns>
    private double PoliceDistance(ParkingBay bay, Point scene)
    {
        var stand = bay.Position + new Point(-bay.Direction.Z, bay.Direction.X) * (bay.Offset < 5.1 ? 1.7 : -1.7);
        return stand.Distance(scene) + (town.WalkDetours.CrossesRoad(scene, stand) ? 30 : 0);
    }

    /// <summary>
    /// Filters curb spaces for wagon access, excluding reserved uses and occupied vehicle footprints.
    /// </summary>
    /// <returns>Free response bays outside the station, in parking inventory order.</returns>
    private IEnumerable<ParkingBay> ResponseBays() => town.Parking.Bays
        .Where(b => b.CarId < 0 && b.Id != policeBase && !b.IsTowStand && !b.IsBicycle && !b.IsService &&
            town.Visitors.ActiveRoadUsers().All(c => !Society.VehicleFootprintsOverlap(b.Position, b.Yaw, c.Position, c.Yaw, "police", c.Kind)));

    /// <summary>
    /// Selects a vacant curb for the wagon, keeping the station bay and dedicated spaces clear.
    /// </summary>
    /// <param name="scene">The point the officer needs to reach after parking.</param>
    /// <returns>The available bay with the lowest approach cost, or <see langword="null"/> if none is clear.</returns>
    internal ParkingBay? ResponseBay(Point scene) => ResponseBays().MinBy(b => PoliceDistance(b, scene));

    /// <summary>
    /// Reroutes an outbound wagon around a blocked final turn, keeping the station stand for returns
    /// and booking. Releases the original bay only after finding a reachable alternative.
    /// </summary>
    /// <param name="wagon">The police vehicle approaching the junction.</param>
    /// <param name="inbound">The lane from which the replacement route must start.</param>
    /// <param name="target">The reserved bay on the blocked lane.</param>
    /// <param name="stop">The upcoming junction stop used to test exit space.</param>
    internal void DivertPoliceArrival(Car wagon, Lane inbound, ParkingBay target, Stop stop)
    {
        if (Run is not { Stage: PoliceStage.Outward, Redirecting: false } run ||
            !town.Recovery.Repairs.Values.Any(j => j.Stage <= RecoveryStage.Hitching && j.Lane.Id == target.LaneId) ||
            town.HasExitRoom(wagon, stop)) return;
        wagon.RetryAt = town.Elapsed + 3;
        var scene = new Point(wagon.TripX, wagon.TripZ);
        foreach (var bay in ResponseBays().Where(b => b.Position.Distance(scene) <= 40).OrderBy(b => PoliceDistance(b, scene)))
        {
            if (town.Recovery.ServicePath(inbound, town.Parking.Lanes[bay.LaneId]) is not { Length: > 1 } path) continue;
            target.CarId = -1;
            run.Curb = bay;
            town.Society.FollowLanes(wagon, path, bay, null);
            return;
        }
    }

    private int ScheduledDriver => DayShift ? DeskOfficer : NightOfficer;

    /// <summary>
    /// Checks shift coverage during a call. A driver can cover the incoming officer’s post through booking,
    /// while the day beat keeps its posted hours.
    /// </summary>
    /// <param name="id">The officer's resident ID.</param>
    /// <returns><see langword="true"/> if the officer is currently covering the shift or a continuing call.</returns>
    internal bool OnShift(int id) => id == BeatOfficer ? DayShift || FootCall != null : id == (Run?.Officer ?? ScheduledDriver);
    internal PoliceRun? FootCall => Run is { FootResponse: true } ? Run :
        waitingFight is { FootResponse: true } ? waitingFight : null;

    /// <summary>
    /// Checks whether police assignments, custody or release currently control a resident.
    /// </summary>
    /// <param name="id">The resident ID to check against both active and queued calls.</param>
    /// <returns><see langword="true"/> for assigned officers, detainees, participants and spectators.</returns>
    internal bool IsPoliceDuty(int id) => OnShift(id) || town.Brain.Custody.ContainsKey(id) || releasing.Contains(id) ||
        Run is { } run && (run.Officer == id || Array.IndexOf(run.People, id) >= 0 || run.Spectators.ContainsKey(id)) ||
        waitingFight is { } queued && (Array.IndexOf(queued.People, id) >= 0 || queued.Spectators.ContainsKey(id));

    /// <summary>
    /// Coordinates shifts and custody releases, dispatches available officers and advances
    /// both the current patrol and any fight awaiting the wagon.
    /// </summary>
    /// <param name="brain">The controller that supplies pending fights and tracks custody and duty outcomes.</param>
    /// <param name="skipShift"><see langword="true"/> to place eligible on-duty officers at the station after a clock jump.</param>
    /// <param name="refreshOnly"><see langword="true"/> to refresh assignments without advancing calls, patrols or releases.</param>
    internal void Update(IntelligenceWorld brain, bool skipShift, bool refreshOnly = false)
    {
        if (!refreshOnly && releasing.Count > 0)
            foreach (var id in releasing)
            {
                if (town.Residents[id].VisitStage != "" && id < town.Population) continue;
                brain.ReleaseDuty(id, brain.Custody, id < town.Population ? DecisionOutcome.Completed : DecisionOutcome.Interrupted,
                    id < town.Population ? "Released from police custody." : "The resident left the simulation.");
                releasing.Remove(id);
            }
        foreach (var (id, release) in brain.Custody)
        {
            if (!refreshOnly && town.Elapsed + 1e-8 >= release)
            {
                brain.Custody.Remove(id);
                releasing.Add(id);
                PoliceOrder(town.Residents[id], Desk, "Leaving the police station after release.");
                brain.RecallSaturday(id, "Released from the police station after serving my time.", new());
            }
            else if (id < town.Population)
                PoliceOrder(town.Residents[id], Desk, "Serving time in the station cells.", "prisoner", inside: true);
        }

        var wagon = town.Cars[Wagon];
        if (skipShift)
            foreach (var id in Officers)
                if (id < town.Population && OnShift(id) && Run?.Officer != id && !(id == BeatOfficer && FootCall != null) &&
                    town.Residents[id] is { Crossing: false, VehicleId: null } n)
                {
                    town.Homes.EndStay(brain, id);
                    town.Homes.ArriveDuringClockJump(n, policeDoor);
                }
        if (!refreshOnly && Wagon < town.Traffic && !wagon.Pending)
        {
            var driver = ScheduledDriver;
            // The fourth and final bed can be promised only once. Only one
            // additional scuffle can wait behind a call already in progress.
            if (driver < town.Population && waitingFight == null && brain.Custody.Count + (Run?.People.Length ?? 0) <= 2 &&
                brain.TryTakeFight(out var a, out var b))
                DispatchFight(a, b, driver);
            // An empty closing patrol takes the call now, including mid-trip.
            // A turn already underway must finish before choosing a new lane.
            if (waitingFight != null && Run is { Incident: null, People.Length: 0 } patrol)
            {
                waitingFight.Officer = patrol.Officer;
                if (wagon.Occupants.Contains(patrol.Officer))
                {
                    waitingFight.Redirecting = true;
                    waitingFight.Begin(PoliceStage.Outward);
                }
                Run = waitingFight;
                waitingFight = null;
            }
            if (DayShift && BeatOfficer < town.Population && FootCall == null &&
                town.Residents[BeatOfficer].VehicleId == null)
            {
                var call = Run is { Incident.Kind: "fight", Stage: < PoliceStage.Approach } ? Run : waitingFight;
                if (call != null) call.FootResponse = true;
            }
            if (Run == null && driver < town.Population && wagon.CurrentBay == policeBase &&
                !wagon.Trip && !wagon.Broken && wagon.Occupants.Count == 0)
            {
                if (waitingFight != null)
                {
                    Run = waitingFight;
                    waitingFight = null;
                    Run.Officer = driver;
                }
                else if (ClosingPatrol && ResponseBay(town.VenueVisits.Places[0].Doorstep) is { } curb)
                    Run = new(driver, curb);
            }
        }

        foreach (var id in Officers)
        {
            if (id >= town.Population) continue;
            if (!IsPoliceDuty(id))
            {
                if (brain.GetCurrentIntent(id).Activity == "police")
                {
                    // The final call may already have closed at booking while the
                    // officer was still physically on duty until the next update.
                    brain.EndDutyDecision(id, this, DecisionOutcome.Completed, "The police shift ended.");
                    brain.ReleaseDuty(id);
                }
                continue;
            }
            town.Homes.EndStay(brain, id);
            if (Run?.Officer == id) continue;
            var n = town.Residents[id];
            if (id == BeatOfficer)
            {
                if (FootCall is { } call)
                {
                    PoliceOrder(n, call.OfficerMark, call.SecuredAt < 0 ? "Responding to a fight on foot." :
                        "Holding both fighters for the police wagon.", call.SecuredAt < 0 ? "" : "arrest", operation: call);
                    var toward = call.Marks[0] - n.Position;
                    if (AtPoliceMark(n, call.OfficerMark)) n.Yaw = Math.Atan2(toward.X, toward.Z);
                    continue;
                }
                if (!refreshOnly && AtPoliceMark(n, Beat[beatStop])) beatStop = (beatStop + 1) % Beat.Length;
                PoliceOrder(n, Beat[beatStop], "Walking the beat around the town green.");
            }
            else PoliceOrder(n, Desk, "On duty at the police station, ready to take calls.", "worker", inside: true);
        }
        if (refreshOnly) return;
        if (waitingFight != null) HoldScene(waitingFight);
        if (Run != null) AdvanceRun(brain, Run, wagon);
    }

    /// <summary>
    /// Tests whether a resident has arrived on foot and is free to take part in the scene.
    /// </summary>
    /// <param name="n">The resident whose travel state and position are checked.</param>
    /// <param name="target">The required standing position.</param>
    /// <param name="precise">Whether to use a tolerance of 0.06 distance units instead of 0.3.</param>
    /// <returns><see langword="true"/> when the resident is within tolerance and free of other movement constraints.</returns>
    private static bool AtPoliceMark(Resident n, Point target, bool precise = false) => n.VisitStage == "" && !n.Crossing &&
        !n.VehicleId.HasValue && n.CourtesyPoint == null && n.Position.Distance(target) < (precise ? .06 : .3);

    /// <summary>
    /// Issues a movement or stationary assignment and ties the decision to its call,
    /// custody record or scheduled shift. Unchanged orders keep their existing intent.
    /// </summary>
    /// <param name="n">The officer, participant or spectator receiving the order.</param>
    /// <param name="goal">The assigned position or station entrance.</param>
    /// <param name="story">The description displayed for this duty.</param>
    /// <param name="pose">The gesture to perform at the destination, if any.</param>
    /// <param name="inside">Whether the resident should enter the station on arrival.</param>
    /// <param name="precise">Whether arrival requires the tighter tolerance used for scene positions.</param>
    /// <param name="operation">The call responsible for the order, if applicable.</param>
    internal void PoliceOrder(Resident n, Point goal, string story, string pose = "", bool inside = false, bool precise = false,
        PoliceRun? operation = null)
    {
        var brain = town.Brain;
        var arrived = AtPoliceMark(n, goal, precise) || inside && n.VisitStage.Length > 0 && n.Node == policeDoor;
        var previous = brain.GetCurrentIntent(n.Id);
        var entering = inside && arrived;
        if (brain.Assigned(n.Id) && previous.Narrative == story && previous.Gesture == pose &&
            previous.DestinationX == goal.X && previous.DestinationZ == goal.Z && previous.Inside == entering &&
            previous.Travelling == !arrived && previous.VehicleId == n.VehicleId) return;
        var intent = new AgentIntent(pose == "prisoner" ? "custody" : "police", story, goal.X, goal.Z,
            !arrived, entering, false, n.VehicleId, null, "police", pose, town.Elapsed + 3600, []);
        if (operation?.Incident is { } incident)
        {
            var spectator = operation.Spectators.ContainsKey(n.Id);
            var officer = operation.Officer == n.Id || n.Id == BeatOfficer;
            brain.Assign(n.Id, intent, operation, spectator ? DecisionType.AssignedActivity : DecisionType.EmergencyOverride,
                new(spectator ? "Fight spectator" : officer ? "Police response" : "Police intervention", incident.Title,
                    EventId: incident.Id, Eligibility: spectator ? "Nearby adult walker" : officer ? "Officer on call" : "Involved in the incident"));
        }
        else if (brain.Custody.ContainsKey(n.Id) || releasing.Contains(n.Id))
            brain.Assign(n.Id, intent, brain.Custody, DecisionType.AssignedActivity, Custody);
        else
            brain.Assign(n.Id, intent, this, DecisionType.ScheduledObligation, n.Id == NightOfficer ? NightDuty : DayDuty);
    }

    /// <summary>
    /// Starts an eligible fight and queues the response if the wagon already has a call.
    /// </summary>
    /// <param name="a">The first participant's resident ID.</param>
    /// <param name="b">The second participant's resident ID.</param>
    /// <param name="officer">The responding officer's resident ID.</param>
    internal void DispatchFight(int a, int b, int officer)
    {
        if (town.Events.Fight.TryStart(a, b, officer) is not { } call) return;
        if (Run == null) Run = call;
        else waitingFight = call;
    }

    /// <summary>
    /// Looks beside and along the line of participants for a clear place for the officer to stand.
    /// </summary>
    /// <param name="center">The center of the arrest scene.</param>
    /// <param name="axis">The unit direction along the line of participants.</param>
    /// <returns>The first suitable off-road position, or <see langword="null"/> if none is clear.</returns>
    internal Point? ArrestMark(Point center, Point axis)
    {
        var side = new Point(-axis.Z, axis.X);
        foreach (var offset in new[] { side * 1.3, side * -1.3, axis * 1.8, axis * -1.8,
            axis * 1.15 + side * .4, axis * -1.15 + side * .4, axis * 1.15 - side * .4, axis * -1.15 - side * .4 })
        {
            var mark = center + offset;
            if (town.Courtesy.OnRoad(mark) || !town.SceneGeometry.StandingRoom(mark) || TownLayout.Obstacles.Any(w => mark.X > w.MinX - .2 && mark.X < w.MaxX + .2 &&
                mark.Z > w.MinZ - .2 && mark.Z < w.MaxZ + .2)) continue;
            if (WalkDetours.WalkingBodyClear(center, mark, town.Society.NearbyCars(center, 6), .35)) return mark;
        }
        return null;
    }

    /// <summary>
    /// Finds patrons on actual walks home who can be considered for a closing-time stop.
    /// </summary>
    /// <returns>Each candidate and the number of rounds they completed at the bar.</returns>
    internal IEnumerable<(Resident Patron, int Rounds)> ClosingPatrons()
    {
        foreach (var d in town.Schedule.Duties.Values)
        {
            // A clock shortcut stages the crowd without serving real drinks.
            if (d.WalkHome is not { Staged: false, Severe: false, Outside: >= 0, NextStop: NightStop.None } walk ||
                d.Pose is not ("stagger" or "steady") ||
                d.Actor >= town.Population || d.Actor == town.Cars[VehicleRecovery.Wrecker].OwnerId) continue;
            yield return (town.Residents[d.Actor], walk.CompletedRounds);
        }
    }

    /// <summary>
    /// Keeps participants at their assigned positions, updates the fight phase
    /// and turns each participant toward the other fighter or the officer.
    /// </summary>
    /// <param name="run">The active or queued call whose participants should remain at the scene.</param>
    private void HoldScene(PoliceRun run)
    {
        var phase = FightPhase.Waiting;
        if (run.Incident?.Kind == "fight")
        {
            var officerAtMark = run.FootResponse && AtPoliceMark(town.Residents[BeatOfficer], run.OfficerMark) ||
                run.Stage == PoliceStage.Approach && AtPoliceMark(town.Residents[run.Officer], run.OfficerMark);
            phase = town.Events.Fight.Advance(run, AtScene(run), officerAtMark);
        }
        for (int i = 0; i < run.People.Length; i++)
        {
            var n = town.Residents[run.People[i]];
            var other = run.Incident?.Kind == "fight" && run.SecuredAt < 0 ?
                town.Residents[run.People[1 - i]] : town.Residents[run.FootResponse ? BeatOfficer : run.Officer];
            var direction = other.Position - n.Position;
            n.Yaw = Math.Atan2(direction.X, direction.Z);
            var (story, pose) = phase switch
            {
                FightPhase.Exchange => ("Scuffling with a neighbor.", "fight"),
                FightPhase.Down when i == run.KnockedOut => ("Knocked out on the pavement.", "knockout"),
                FightPhase.Recovery when i == run.KnockedOut => ("Getting back on my feet.", "recovering"),
                FightPhase.Down or FightPhase.Recovery => ("Backing away from the fight.", "standingback"),
                _ when run.Stage == PoliceStage.Arrest || run.SecuredAt >= 0 => ("Under arrest.", "detained"),
                _ => ("Waiting for the officer.", "")
            };
            PoliceOrder(n, run.Marks[i], story, pose, precise: run.Incident?.Kind == "fight", operation: run);
        }
    }

    /// <summary>
    /// Replaces a closing patrol's route with a response route once the wagon can turn safely.
    /// Leaves the request pending if the current maneuver or lack of a bay prevents rerouting.
    /// </summary>
    /// <param name="run">The new call that took over the patrol.</param>
    /// <param name="wagon">The moving wagon whose route and curb reservation may change.</param>
    private void RedirectPatrol(PoliceRun run, Car wagon)
    {
        if (wagon.CurrentBay >= 0 || wagon.TargetBay < 0 || wagon.ManeuverUntil > wagon.Distance ||
            wagon.Passed.Count > 0 || UpcomingStop(wagon) is not { } next ||
            next.Distance - wagon.Distance < StopGap - .01) return;
        var heading = Point.FromYaw(wagon.Yaw);
        var inbound = town.Parking.Lanes.FirstOrDefault(l => l.To == next.Node && l.Direction.Distance(heading) < .01);
        var scene = new Point(run.Incident!.X, run.Incident.Z);
        if (inbound == null || ResponseBay(scene) is not { } target) return;
        town.Parking.Bays[wagon.TargetBay].CarId = -1;
        run.Curb = target;
        wagon.TripX = scene.X;
        wagon.TripZ = scene.Z;
        town.Society.FollowLanes(wagon, town.Parking.FindLanePath(inbound.Id, target.LaneId), target, null);
        run.Redirecting = false;
    }

    /// <summary>
    /// Advances the current dispatch stage, waiting for the officer, passengers or vehicle
    /// as needed. Booking starts custody only once everyone is inside the station.
    /// </summary>
    /// <param name="brain">The controller that records duty outcomes, custody terms and the incident resolution.</param>
    /// <param name="run">The active patrol or incident and its current stage.</param>
    /// <param name="wagon">The wagon shared by the officer and any detainees.</param>
    private void AdvanceRun(IntelligenceWorld brain, PoliceRun run, Car wagon)
    {
        var officer = town.Residents[run.Officer];
        var places = 4 - brain.Custody.Count - (waitingFight?.People.Length ?? 0);
        if (run is { Stage: PoliceStage.Approach or PoliceStage.Arrest, Incident.Kind: "arrest", People.Length: 1 } && places >= 2)
            town.Events.Arrest.TryMakeArrest(run, places, town.VenueVisits.Places[0].Doorstep);
        if (run is { Stage: <= PoliceStage.Arrest, Incident: not null }) HoldScene(run);
        var stand = town.Society.VehicleDoorStand(wagon);
        switch (run.Stage)
        {
            case PoliceStage.Dispatch:
                PoliceOrder(officer, stand, "Heading to the police wagon.", operation: run);
                if (!run.Held(AtPoliceMark(officer, stand), town.Elapsed, 1)) return;
                // The officer may have walked several blocks since the call.
                // Recheck the curb reservation immediately before departing.
                var scene = run.Incident is { } e ? new Point(e.X, e.Z) : town.VenueVisits.Places[0].Doorstep;
                var curb = run.Curb.CarId < 0 ? run.Curb : ResponseBay(scene);
                if (curb == null) return;
                run.Curb = curb;
                Embark(wagon, officer);
                wagon.Cruise = 4.75;
                town.Society.PlanTrip(wagon, scene, curb);
                run.Begin(PoliceStage.Outward);
                break;
            case PoliceStage.Outward:
                if (run.Redirecting) RedirectPatrol(run, wagon);
                PoliceOrder(officer, run.Curb.Position, PoliceResponding ? "Driving to the fight." : "Driving to Ott’s Bar for closing patrol.", operation: run);
                if (!Unload(wagon, run)) return;
                run.Begin(run.Redirecting ? PoliceStage.Dispatch : PoliceResponding ? PoliceStage.Approach : PoliceStage.Patrol);
                run.Redirecting = false;
                break;
            case PoliceStage.Patrol:
                PoliceOrder(officer, town.VenueVisits.Places[0].Doorstep + new Point(1.1, .45), "Watching Ott’s Bar at closing time.");
                if (town.Events.Arrest.TryMakeArrest(run, places, town.VenueVisits.Places[0].Doorstep)) HoldScene(run);
                if (!ClosingPatrol) run.Begin(PoliceStage.Boarding);
                break;
            case PoliceStage.Approach:
                PoliceOrder(officer, run.OfficerMark, "Approaching the disturbance.", operation: run);
                if (run.FootResponse && officer.Position.Distance(run.OfficerMark) < 1.5)
                {
                    brain.EndDutyDecision(BeatOfficer, run, DecisionOutcome.Completed, "The wagon officer took over at the scene.");
                    run.FootResponse = false;
                }
                if (AtPoliceMark(officer, run.OfficerMark) && AtScene(run) &&
                    (run.Incident?.Kind != "fight" || town.Events.Fight.ScenePhase(run) == FightPhase.Finished))
                    run.Begin(PoliceStage.Arrest);
                break;
            case PoliceStage.Arrest:
                PoliceOrder(officer, run.OfficerMark, "Making an arrest.", "arrest", operation: run);
                var facing = run.Marks[0] - officer.Position;
                officer.Yaw = Math.Atan2(facing.X, facing.Z);
                if (run.Held(AtPoliceMark(officer, run.OfficerMark) && AtScene(run), town.Elapsed, 3))
                    run.Begin(PoliceStage.Boarding);
                break;
            case PoliceStage.Boarding:
                var forward = Point.FromYaw(wagon.Yaw);
                var ready = true;
                for (int i = 0; i <= run.People.Length; i++)
                {
                    var walker = i == 0 ? officer : town.Residents[run.People[i - 1]];
                    var target = stand + forward * (1 - i);
                    PoliceOrder(walker, target, i == 0 ? "Returning to the police wagon." : "Being escorted to the police wagon.",
                        i == 0 ? "" : "detained", operation: run);
                    ready &= AtPoliceMark(walker, target);
                }
                if (!run.Held(ready, town.Elapsed, 1.4)) return;
                Embark(wagon, officer);
                foreach (var id in run.People) Embark(wagon, town.Residents[id]);
                town.Society.PlanTrip(wagon, Desk, town.Parking.Bays[policeBase]);
                run.Begin(PoliceStage.Return);
                break;
            case PoliceStage.Return:
                PoliceOrder(officer, Desk, "Driving back to the police station.", operation: run);
                foreach (var id in run.People) PoliceOrder(town.Residents[id], Desk, "Riding to the station in police custody.", operation: run);
                if (!Unload(wagon, run)) return;
                run.Begin(PoliceStage.Booking);
                break;
            case PoliceStage.Booking:
                PoliceOrder(officer, Desk, "Back at the station.", "worker", inside: true, operation: run);
                foreach (var id in run.People)
                    PoliceOrder(town.Residents[id], Desk, "Entering the station for booking.", "detained", inside: true, operation: run);
                if (!InsideStation(officer) || run.People.Any(id => !InsideStation(town.Residents[id]))) return;
                var term = run.Incident?.Kind == "fight" ? 4 : 2;
                foreach (var id in run.People)
                {
                    brain.EndDutyDecision(id, run, DecisionOutcome.Completed, "Booked at the police station.");
                    brain.Custody.Add(id, town.Elapsed + term / TownHoursPerSecond);
                    brain.RecallSaturday(id, $"Booked at the police station for {term} hours.", new(), officer.Id);
                    PoliceOrder(town.Residents[id], Desk, "Serving time in the station cells.", "prisoner", inside: true);
                }
                if (run.Incident != null)
                {
                    brain.ClosePoliceEvent(run.Incident, $"Booked at the station for {term} hours.");
                    brain.EndDutyDecision(officer.Id, run, DecisionOutcome.Completed, "Completed booking at the police station.");
                }
                Run = null;
                break;
        }
    }

    internal bool InsideStation(Resident n) => n.Node == policeDoor && n.VisitStage == "inside" && n.Aisle >= 1;

    /// <summary>
    /// Checks every participant's arrival at their assigned position, using tighter spacing for fights.
    /// </summary>
    /// <param name="run">The call whose participant positions must be checked.</param>
    /// <returns><see langword="true"/> when all participants are in place. The officer is checked separately.</returns>
    private bool AtScene(PoliceRun run)
    {
        for (int i = 0; i < run.People.Length; i++)
            if (!AtPoliceMark(town.Residents[run.People[i]], run.Marks[i], precise: run.Incident?.Kind == "fight")) return false;
        return true;
    }

    /// <summary>
    /// Ends a participant’s walking route and synchronizes their pose and occupancy with the wagon.
    /// </summary>
    /// <param name="wagon">Police vehicle receiving the occupant.</param>
    /// <param name="n">Officer or passenger who has finished boarding.</param>
    private static void Embark(Car wagon, Resident n)
    {
        Homes.ResetJourney(n);
        wagon.Occupants.Add(n.Id);
        n.VehicleId = wagon.Id;
        n.Position = wagon.Position;
        n.Yaw = wagon.Yaw;
    }

    /// <summary>
    /// Waits until the parked wagon can discharge everyone, then places each occupant
    /// beside the vehicle and reconnects them to the walking network.
    /// </summary>
    /// <param name="wagon">The wagon to empty once all exit positions are clear.</param>
    /// <param name="run">The call that identifies the officer and passengers in boarding order.</param>
    /// <returns><see langword="true"/> once everyone is out, or <see langword="false"/> to retry later.</returns>
    private bool Unload(Car wagon, PoliceRun run)
    {
        if (wagon.Trip || wagon.CurrentBay < 0 || wagon.Velocity > .01 || town.Elapsed < wagon.StayUntil) return false;
        var stand = town.Society.VehicleDoorStand(wagon);
        var direction = town.Parking.Bays[wagon.CurrentBay].Direction;
        for (int i = 0; i < wagon.Occupants.Count; i++)
        {
            var exit = stand + direction * (1 - i);
            if (!town.SceneGeometry.WalkingPositionClear(exit) || town.Society.VehicleBlocksStep(exit, exit)) return false;
        }
        for (int i = 0; i < wagon.Occupants.Count; i++)
        {
            var n = town.Residents[i == 0 ? run.Officer : run.People[i - 1]];
            Homes.ResetJourney(n);
            n.VehicleId = null;
            n.Position = stand + direction * (1 - i);
            n.Node = town.WalkDetours.NearestWalkNode(n.Position);
        }
        wagon.Occupants.Clear();
        return true;
    }

    /// <summary>
    /// Handles the short final approach to a police assignment when it is directly reachable.
    /// Ordinary pedestrian movement still handles crossings and detours.
    /// </summary>
    /// <param name="n">The resident following the order.</param>
    /// <param name="intent">The assignment's travel state, destination and narrative.</param>
    /// <param name="dt">The duration of this step in simulation seconds.</param>
    /// <returns><see langword="true"/> if this controller handled the step, including a detour around a sleeper.</returns>
    internal bool StepPolice(Resident n, AgentIntent intent, double dt)
    {
        if (!intent.Travelling)
        {
            if (n.Path.Count > 0 || n.Detour.Count > 0) Homes.ResetJourney(n);
            return false;
        }
        var goal = new Point(intent.DestinationX, intent.DestinationZ);
        var delta = goal - n.Position;
        if (delta.Length > 9 || !town.SceneGeometry.ClearScenePath(n.Position, goal)) return false;
        if (town.NightWalks.SkirtSleeper(n, goal, dt)) return true;
        if (n.Path.Count > 0 || n.Detour.Count > 0) Homes.ResetJourney(n);
        n.Position += delta.Normalized * Math.Min(delta.Length, dt * n.WalkingPace);
        n.Yaw = Math.Atan2(delta.X, delta.Z);
        n.Walking = true;
        n.State = intent.Narrative;
        return true;
    }

    /// <summary>
    /// Selects the station, fight or arrest animation for a participant and computes its progress.
    /// </summary>
    /// <param name="n">The resident being drawn.</param>
    /// <returns>The matching pose, or <see langword="null"/> when no police animation applies.</returns>
    internal ActivityPose? PolicePose(Resident n)
    {
        if (n.VehicleId.HasValue) return null;
        if (n.Node == policeDoor && n.VisitStage == "inside")
        {
            if (town.Brain.Custody.ContainsKey(n.Id) || releasing.Contains(n.Id) ||
                Run is { Stage: PoliceStage.Booking } booking && Array.IndexOf(booking.People, n.Id) >= 0)
                return new("room/place-6", "prisoner", n.Position.X, n.Position.Z, n.Yaw, n.Aisle);
            if (n.Role == "officer") return new("room/place-6", "worker", n.Position.X, n.Position.Z, n.Yaw, n.Aisle);
        }
        var run = n.Id == BeatOfficer ? FootCall : waitingFight is { } waiting &&
            (Array.IndexOf(waiting.People, n.Id) >= 0 || waiting.Spectators.ContainsKey(n.Id)) ? waiting : Run;
        if (run?.Incident is not { } e || n.VisitStage.Length > 0 || n.Walking) return null;
        if (run.Spectators.TryGetValue(n.Id, out var mark))
            return AtPoliceMark(n, mark, precise: true) ? new($"{e.Id}/watch/{n.Id}", "spectator", n.Position.X, n.Position.Z,
                n.Yaw, Math.Clamp((town.Elapsed - run.FightStart) / Fight.ExchangeDuration, 0, 1)) : null;
        var index = Array.IndexOf(run.People, n.Id);
        if (n.Id != run.Officer && n.Id != BeatOfficer && index < 0) return null;
        var pose = town.Brain.GetCurrentIntent(n.Id).Gesture;
        var age = town.Elapsed - run.FightStart;
        var progress = pose switch
        {
            "fight" => age / Fight.ExchangeDuration,
            "knockout" or "standingback" => (age - Fight.ExchangeDuration) / Fight.KnockoutDuration,
            "recovering" => (age - Fight.ExchangeDuration - Fight.KnockoutDuration) / Fight.RecoveryDuration,
            "arrest" or "detained" when run.SecuredAt >= 0 => (town.Elapsed - run.SecuredAt) / 3,
            "arrest" or "detained" => run.Stage == PoliceStage.Arrest && run.Ready >= 0 ? (town.Elapsed - run.Ready) / 3 : 1,
            _ => -1
        };
        if (progress < -1e-8) return null;
        // Choreography uses the same two roles even when the other adult loses.
        if (pose == "fight") index = index == run.KnockedOut ? 1 : 0;
        return new($"{e.Id}/{index}", pose, n.Position.X, n.Position.Z, n.Yaw, Math.Clamp(progress, 0, 1));
    }

    /// <summary>
    /// Follows a police incident from its original location to the participants or returning wagon.
    /// </summary>
    /// <param name="e">The bulletin event to match against current and queued calls.</param>
    /// <returns>The current title, position and optional vehicle or resident IDs for camera tracking.</returns>
    internal (string Title, Point Position, int? Car, int? Person, int? Partner) PoliceTarget(TownEvent e)
    {
        var run = waitingFight?.Incident == e ? waitingFight : Run;
        if (run == null || e != run.Incident) return (e.Title, new(e.X, e.Z), null, null, null);
        if (run.Stage == PoliceStage.Return) return ("Police wagon returning to the station", town.Cars[Wagon].Position, Wagon, null, null);
        var title = run.Stage switch
        {
            PoliceStage.Arrest => "Making an arrest",
            PoliceStage.Boarding => "Walking to the police wagon",
            PoliceStage.Booking => "Booking at the police station",
            _ when run.SecuredAt >= 0 => "Both fighters detained · awaiting the wagon",
            _ when town.Events.Fight.ScenePhase(run) == FightPhase.Down => $"{town.Residents[run.People[run.KnockedOut]].Name} is knocked out",
            _ when town.Events.Fight.ScenePhase(run) == FightPhase.Recovery => "Getting back on their feet",
            _ when town.Events.Fight.ScenePhase(run) == FightPhase.Finished => "Police responding to a fight",
            _ => e.Title
        };
        var subject = town.Residents[run.People[0]];
        return (title, subject.Position, null, subject.Id, run.People.Length == 2 ? run.People[1] : run.Officer);
    }

    /// <summary>
    /// Releases inactive spectators and cancels calls that lost a required participant or vehicle
    /// after a density change. An available officer can still return the wagon.
    /// </summary>
    internal void RetirePoliceCall()
    {
        if (waitingFight != null) town.Events.Fight.ReleaseSpectators(waitingFight, inactiveOnly: true);
        if (town.Population <= BeatOfficer && FootCall is { } foot)
        {
            town.Brain.EndDutyDecision(BeatOfficer, foot, DecisionOutcome.Interrupted, "The beat officer left the simulation.");
            foot.FootResponse = false;
        }
        if (Run != null) town.Events.Fight.ReleaseSpectators(Run, inactiveOnly: true);
        if (waitingFight is { } waiting && (Wagon >= town.Traffic || waiting.People.Any(id => id >= town.Population)))
        {
            town.Events.Fight.ReleaseSpectators(waiting, cancelled: true);
            town.Brain.ClosePoliceEvent(waiting.Incident!, "The patrol was stood down.");
            foreach (var id in waiting.People)
                town.Brain.ReleaseDuty(id, waiting, DecisionOutcome.Interrupted, "The patrol was stood down.");
            waitingFight = null;
        }
        if (Run is not { } run || Wagon < town.Traffic && run.Officer < town.Population && run.People.All(id => id < town.Population)) return;
        town.Events.Fight.ReleaseSpectators(run, cancelled: true);
        if (run.Incident != null) town.Brain.ClosePoliceEvent(run.Incident, "The patrol was stood down.");
        foreach (var id in run.People)
            town.Brain.ReleaseDuty(id, run, DecisionOutcome.Interrupted, "The patrol was stood down.");
        if (Wagon < town.Traffic && run.Officer < town.Population && !town.Cars[Wagon].Pending &&
            run.Stage is PoliceStage.Outward or PoliceStage.Approach or PoliceStage.Arrest or PoliceStage.Boarding)
        {
            run.Incident = null;
            run.FootResponse = run.Redirecting = false;
            run.People = [];
            if (run.Stage != PoliceStage.Outward) run.Begin(PoliceStage.Boarding);
            return;
        }
        town.Brain.ReleaseDuty(run.Officer, run.Incident == null ? this : run, DecisionOutcome.Interrupted, "The patrol was stood down.");
        if (town.Cars[Wagon].CurrentBay >= 0 && town.Cars[Wagon].CurrentBay != policeBase)
        {
            town.Parking.Bays[town.Cars[Wagon].CurrentBay].CarId = -1;
            town.Cars[Wagon].CurrentBay = -1;
            town.Cars[Wagon].Pending = true;
        }
        Run = null;
    }

    /// <summary>
    /// Clears patrol and release state after a clock change, frees wagon reservations
    /// and places passengers and residents in custody at the station.
    /// </summary>
    internal void ResetPolice()
    {
        waitingFight = null;
        releasing.Clear();
        if (Run != null)
        {
            var wagon = town.Cars[Wagon];
            foreach (var rider in wagon.Occupants)
            {
                town.Residents[rider].VehicleId = null;
                town.Homes.ArriveDuringClockJump(town.Residents[rider], policeDoor);
            }
            wagon.Occupants.Clear();
            wagon.Trip = false;
            wagon.Pending = true;
            wagon.Passed.Clear();
            wagon.CurrentBay = wagon.TargetBay = -1;
            foreach (var bay in town.Parking.Bays.Where(b => b.CarId == Wagon)) bay.CarId = -1;
            Run = null;
        }
        beatStop = 0;
        foreach (var id in town.Brain.Custody.Keys)
            town.Homes.ArriveDuringClockJump(town.Residents[id], policeDoor);
    }
}
