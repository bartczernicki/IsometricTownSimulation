using Americana.Simulation.Intelligence;

namespace Americana.Simulation;

public sealed partial class TownSimulation
{
    internal const int Wagon = 1;
    private const int DeskOfficer = 3, BeatOfficer = 12, NightOfficer = 14;
    private static readonly int[] Officers = [DeskOfficer, BeatOfficer, NightOfficer];
    private static readonly Point[] Beat = [new(14.9, 14.9), new(-14.9, 14.9), new(-14.9, -14.9), new(14.9, -14.9)];
    private int policeBase, policeDoor, beatStop;
    private Point Desk => walks[policeDoor].Position;
    private bool DayShift => ClockHour is >= 7 and < 19;
    // Leave early enough for signal queues and the walk from the curb.
    private bool ClosingPatrol => ClockHour is >= 21 or < 2.5;
    private bool PoliceResponding => policeRun?.Incident is not null;
    private string WagonStatus => policeRun == null ? "Police wagon · on call at the station" :
        PoliceResponding ? "Police wagon · responding to a call" : "Police wagon · closing patrol";

    // A single run reserves the officer, vehicle and places in the cells. A
    // shift change cannot release a driver or a passenger in a moving wagon.
    private enum PoliceStage { Dispatch, Outward, Patrol, Approach, Arrest, Boarding, Return, Booking }
    private sealed class PoliceRun(int officer, ParkingBay curb)
    {
        public int Officer = officer;
        public ParkingBay Curb = curb;
        public PoliceStage Stage;
        public TownEvent? Incident;
        public int[] People = [];
        public Point OfficerMark;
        public Point[] Marks = [];
        public double Ready = -1, FightStart = -1, NextAudience;
        public double SecuredAt = -1;
        public bool Redirecting, FootResponse;
        public int KnockedOut = -1;
        public readonly Dictionary<int, Point> Spectators = [];
        public void Begin(PoliceStage stage) { Stage = stage; Ready = -1; }
        public bool Held(bool together, double now, double seconds)
        {
            if (!together) Ready = -1;
            else if (Ready < 0) Ready = now;
            return Ready >= 0 && now - Ready >= seconds;
        }
    }
    private PoliceRun? policeRun, waitingFight;
    private readonly HashSet<int> releasing = [];

    private void SetUpPolice()
    {
        var site = intelligence!.Site("police");
        policeDoor = walks.Single(w => w.Entrance && w.Position.Distance(new(site.X, site.Z)) < .01).Id;
        policeBase = parkingBays.Where(b => !b.IsService && !b.IsBicycle && !b.IsTowStand)
            .MinBy(b => PoliceDistance(b, Desk))!.Id;
    }

    private double PoliceDistance(ParkingBay bay, Point scene)
    {
        var stand = bay.Position + new Point(-bay.Direction.Z, bay.Direction.X) * (bay.Offset < 5.1 ? 1.7 : -1.7);
        return stand.Distance(scene) + (CrossesRoad(scene, stand) ? 30 : 0);
    }

    private IEnumerable<ParkingBay> ResponseBays() => parkingBays
        .Where(b => b.CarId < 0 && b.Id != policeBase && !b.IsTowStand && !b.IsBicycle && !b.IsService &&
            ActiveRoadUsers().All(c => !VehicleFootprintsOverlap(b.Position, b.Yaw, c.Position, c.Yaw, "police", c.Kind)));

    private ParkingBay? ResponseBay(Point scene) => ResponseBays().MinBy(b => PoliceDistance(b, scene));

    // A car waiting behind a breakdown can block the final turn into the
    // response curb. Approach the same scene from another block. The station
    // stand is still exclusively reserved for returning and booking.
    private void DivertPoliceArrival(Car wagon, Lane inbound, ParkingBay target, Stop stop)
    {
        if (policeRun is not { Stage: PoliceStage.Outward, Redirecting: false } run ||
            !repairs.Values.Any(j => j.Stage <= Stage.Hitching && j.Lane.Id == target.LaneId) ||
            HasExitRoom(wagon, stop)) return;
        wagon.RetryAt = elapsed + 3;
        var scene = new Point(wagon.TripX, wagon.TripZ);
        foreach (var bay in ResponseBays().Where(b => b.Position.Distance(scene) <= 40).OrderBy(b => PoliceDistance(b, scene)))
        {
            if (ServicePath(inbound, lanes[bay.LaneId]) is not { Length: > 1 } path) continue;
            target.CarId = -1;
            run.Curb = bay;
            FollowLanes(wagon, path, bay, null);
            return;
        }
    }

    private int ScheduledDriver => DayShift ? DeskOfficer : NightOfficer;
    // A driver finishing a call covers the incoming officer's post until
    // booking. The day beat still starts and ends at the posted time.
    private bool OnShift(int id) => id == BeatOfficer ? DayShift || FootCall != null : id == (policeRun?.Officer ?? ScheduledDriver);
    private PoliceRun? FootCall => policeRun is { FootResponse: true } ? policeRun :
        waitingFight is { FootResponse: true } ? waitingFight : null;

    private bool IsPoliceDuty(int id) => OnShift(id) || intelligence!.Custody.ContainsKey(id) || releasing.Contains(id) ||
        policeRun is { } run && (run.Officer == id || Array.IndexOf(run.People, id) >= 0 || run.Spectators.ContainsKey(id)) ||
        waitingFight is { } queued && (Array.IndexOf(queued.People, id) >= 0 || queued.Spectators.ContainsKey(id));

    private void UpdatePolice(IntelligenceWorld brain, bool skipShift, bool refreshOnly = false)
    {
        if (!refreshOnly && releasing.Count > 0)
            foreach (var id in releasing)
            {
                if (neighbors[id].VisitStage != "" && id < population) continue;
                brain.ReleaseDuty(id);
                releasing.Remove(id);
            }
        foreach (var (id, release) in brain.Custody)
        {
            if (!refreshOnly && elapsed + 1e-8 >= release)
            {
                brain.Custody.Remove(id);
                releasing.Add(id);
                PoliceOrder(neighbors[id], Desk, "Leaving the police station after release.");
                brain.RecallSaturday(id, "Released from the police station after serving my time.", new());
            }
            else if (id < population)
                PoliceOrder(neighbors[id], Desk, "Serving time in the station cells.", "prisoner", inside: true);
        }

        var wagon = cars[Wagon];
        if (skipShift)
            foreach (var id in Officers)
                if (id < population && OnShift(id) && policeRun?.Officer != id && !(id == BeatOfficer && FootCall != null) &&
                    neighbors[id] is { Crossing: false, VehicleId: null } n)
                {
                    EndStay(brain, id);
                    ArriveDuringClockJump(n, policeDoor);
                }
        if (!refreshOnly && Wagon < traffic && !wagon.Pending)
        {
            var driver = ScheduledDriver;
            // The fourth and final bed can be promised only once. Only one
            // additional scuffle can wait behind a call already in progress.
            if (driver < population && waitingFight == null && brain.Custody.Count + (policeRun?.People.Length ?? 0) <= 2 &&
                brain.TryTakeFight(out var a, out var b))
                StartFight(brain, a, b, driver);
            // An empty closing patrol takes the call now, including mid-trip.
            // A turn already underway must finish before choosing a new lane.
            if (waitingFight != null && policeRun is { Incident: null, People.Length: 0 } patrol)
            {
                waitingFight.Officer = patrol.Officer;
                if (wagon.Occupants.Contains(patrol.Officer))
                {
                    waitingFight.Redirecting = true;
                    waitingFight.Begin(PoliceStage.Outward);
                }
                policeRun = waitingFight;
                waitingFight = null;
            }
            if (DayShift && BeatOfficer < population && FootCall == null &&
                neighbors[BeatOfficer].VehicleId == null)
            {
                var call = policeRun is { Incident.Kind: "fight", Stage: < PoliceStage.Approach } ? policeRun : waitingFight;
                if (call != null) call.FootResponse = true;
            }
            if (policeRun == null && driver < population && wagon.CurrentBay == policeBase &&
                !wagon.Trip && !wagon.Broken && wagon.Occupants.Count == 0)
            {
                if (waitingFight != null)
                {
                    policeRun = waitingFight;
                    waitingFight = null;
                    policeRun.Officer = driver;
                }
                else if (ClosingPatrol && ResponseBay(venues[0].Doorstep) is { } curb)
                    policeRun = new(driver, curb);
            }
        }

        foreach (var id in Officers)
        {
            if (id >= population) continue;
            if (!IsPoliceDuty(id))
            {
                if (brain.GetCurrentIntent(id).Activity == "police") brain.ReleaseDuty(id);
                continue;
            }
            EndStay(brain, id);
            if (policeRun?.Officer == id) continue;
            var n = neighbors[id];
            if (id == BeatOfficer)
            {
                if (FootCall is { } call)
                {
                    PoliceOrder(n, call.OfficerMark, call.SecuredAt < 0 ? "Responding to a fight on foot." :
                        "Holding both fighters for the police wagon.", call.SecuredAt < 0 ? "" : "arrest");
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
        if (policeRun != null) AdvanceRun(brain, policeRun, wagon);
    }

    private static bool AtPoliceMark(Neighbor n, Point target, bool precise = false) => n.VisitStage == "" && !n.Crossing &&
        !n.VehicleId.HasValue && n.CourtesyPoint == null && n.Position.Distance(target) < (precise ? .06 : .3);

    private void PoliceOrder(Neighbor n, Point goal, string story, string pose = "", bool inside = false, bool precise = false)
    {
        var brain = intelligence!;
        var arrived = AtPoliceMark(n, goal, precise) || inside && n.VisitStage.Length > 0 && n.Node == policeDoor;
        var previous = brain.GetCurrentIntent(n.Id);
        var entering = inside && arrived;
        if (brain.Assigned(n.Id) && previous.Narrative == story && previous.Gesture == pose &&
            previous.DestinationX == goal.X && previous.DestinationZ == goal.Z && previous.Inside == entering &&
            previous.Travelling == !arrived && previous.VehicleId == n.VehicleId) return;
        brain.Assign(n.Id, new(pose == "prisoner" ? "custody" : "police", story, goal.X, goal.Z,
            !arrived, entering, false, n.VehicleId, null, "police", pose, elapsed + 3600, []));
    }

    // Form a face-to-face scuffle on the pavement. If either resident
    // has a crossing, reservation, or a vehicle in the way, leave both alone.
    private void StartFight(IntelligenceWorld brain, int a, int b, int officer)
    {
        bool Eligible(int id) => id >= 0 && id < population && !IsPoliceDuty(id) &&
            brain.Residents[id].Appearance!.Category != "child" && neighbors[id].Role is not ("officer" or "newsboy") &&
            neighbors[id] is { Crossing: false, State: not "Waiting to cross", VisitStage: "", VehicleId: null, CourtesyPoint: null } &&
            !inspections.ContainsKey(id) && !IsRecoveryDuty(id) && !duties.ContainsKey(id) && !brain.Assigned(id);
        if (a == b || !Eligible(a) || !Eligible(b) || brain.Events.Count(e => !e.Resolved) >= 16) return;
        var p = neighbors[a].Position;
        var q = neighbors[b].Position;
        if (p.Distance(q) > 4 || OnRoad(p) || OnRoad(q)) return;
        if (FightSpace(p, q, (a + b + (int)elapsed) & 1) is not { } space ||
            ResponseBay(space.Center) is not { } curb) return;
        brain.CommitFight(a, b);
        var fight = new PoliceRun(officer, curb)
        {
            People = [a, b], Marks = [space.Left, space.Right], OfficerMark = space.Officer, KnockedOut = space.Down,
            Incident = brain.NotifyEvent("fight", $"Fight between {neighbors[a].Name} and {neighbors[b].Name}", space.Center.X, space.Center.Z, 3600)
        };
        if (policeRun == null) policeRun = fight;
        else waitingFight = fight;
    }

    private Point? ArrestMark(Point center, Point axis)
    {
        var side = new Point(-axis.Z, axis.X);
        foreach (var offset in new[] { side * 1.3, side * -1.3, axis * 1.8, axis * -1.8,
            axis * 1.15 + side * .4, axis * -1.15 + side * .4, axis * 1.15 - side * .4, axis * -1.15 - side * .4 })
        {
            var mark = center + offset;
            if (OnRoad(mark) || !StandingRoom(mark) || TownLayout.Obstacles.Any(w => mark.X > w.MinX - .2 && mark.X < w.MaxX + .2 &&
                mark.Z > w.MinZ - .2 && mark.Z < w.MaxZ + .2)) continue;
            if (WalkingBodyClear(center, mark, NearbyCars(center, 6), .35)) return mark;
        }
        return null;
    }

    private void CheckClosingTime(IntelligenceWorld brain, PoliceRun run, Neighbor officer)
    {
        var places = 4 - brain.Custody.Count - (waitingFight?.People.Length ?? 0);
        if (ClockHour is < 2 or >= 2.5 || places <= 0 || officer.Crossing ||
            officer.VisitStage != "" || officer.VehicleId.HasValue || brain.Events.Count(e => !e.Resolved) >= 16) return;
        Neighbor? first = null, second = null;
        foreach (var d in duties.Values)
        {
            // Visible intoxication at closing does not count as observed drinks.
            if (d.WalkHome is not { CompletedRounds: 3, Staged: false, Severe: false, Outside: >= 0, NextStop: NightStop.None } ||
                d.Pose is not ("stagger" or "steady") ||
                d.Actor >= population || d.Actor == cars[Wrecker].OwnerId) continue;
            var n = neighbors[d.Actor];
            if (n.Crossing || n.State == "Waiting to cross" || n.VisitStage != "" || n.VehicleId.HasValue ||
                n.CourtesyPoint != null || OnRoad(n.Position) || n.Position.Distance(venues[0].Doorstep) > 10 ||
                officer.Position.Distance(n.Position) > 5 || CrossesRoad(officer.Position, n.Position)) continue;
            if (run.Incident != null)
            {
                // The two counter stools can empty a few seconds apart.
                // Accept a second walker only at the same physical stop.
                if (n.Position.Distance(run.OfficerMark) > 2.5) continue;
                duties.Remove(n.Id);
                run.People = [run.People[0], n.Id];
                run.Marks = [run.Marks[0], n.Position];
                run.Ready = -1;
                return;
            }
            if (first == null) first = n;
            else if (first.Position.Distance(n.Position) <= 3) { second = n; break; }
            if (places == 1) break;
        }
        if (first == null) return;
        var middle = second == null ? first.Position : (first.Position + second.Position) * .5;
        if (ArrestMark(middle, new(1, 0)) is not { } mark) return;
        var names = second == null ? first.Name : $"{first.Name} and {second.Name}";
        run.Incident = brain.NotifyEvent("arrest", $"Public drunkenness at Ott’s Bar · {names}", middle.X, middle.Z, 3600);
        run.People = second == null ? [first.Id] : [first.Id, second.Id];
        run.Marks = second == null ? [first.Position] : [first.Position, second.Position];
        foreach (var id in run.People) duties.Remove(id);
        run.OfficerMark = mark;
        run.Begin(PoliceStage.Approach);
        HoldScene(run);
    }

    private void HoldScene(PoliceRun run)
    {
        var together = AtScene(run);
        if (run.FightStart < 0 && together && run.Incident?.Kind == "fight") run.FightStart = elapsed;
        if (run.Incident?.Kind == "fight" && run.SecuredAt < 0 && together &&
            (run.FootResponse && AtPoliceMark(neighbors[BeatOfficer], run.OfficerMark) ||
             run.Stage == PoliceStage.Approach && AtPoliceMark(neighbors[run.Officer], run.OfficerMark)) &&
            ScenePhase(run) is FightPhase.Exchange or FightPhase.Finished)
            run.SecuredAt = elapsed;
        var phase = ScenePhase(run);
        if (run.Incident?.Kind == "fight") GatherSpectators(run, phase);
        for (int i = 0; i < run.People.Length; i++)
        {
            var n = neighbors[run.People[i]];
            var other = run.Incident?.Kind == "fight" && run.SecuredAt < 0 ?
                neighbors[run.People[1 - i]] : neighbors[run.FootResponse ? BeatOfficer : run.Officer];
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
            PoliceOrder(n, run.Marks[i], story, pose, precise: run.Incident?.Kind == "fight");
        }
    }

    private void RedirectPatrol(PoliceRun run, Car wagon)
    {
        if (wagon.CurrentBay >= 0 || wagon.TargetBay < 0 || wagon.ManeuverUntil > wagon.Distance ||
            wagon.Passed.Count > 0 || UpcomingStop(wagon) is not { } next ||
            next.Distance - wagon.Distance < StopGap - .01) return;
        var heading = new Point(Math.Sin(wagon.Yaw), Math.Cos(wagon.Yaw));
        var inbound = lanes.FirstOrDefault(l => l.To == next.Node && l.Direction.Distance(heading) < .01);
        var scene = new Point(run.Incident!.X, run.Incident.Z);
        if (inbound == null || ResponseBay(scene) is not { } target) return;
        parkingBays[wagon.TargetBay].CarId = -1;
        run.Curb = target;
        wagon.TripX = scene.X;
        wagon.TripZ = scene.Z;
        FollowLanes(wagon, FindLanePath(inbound.Id, target.LaneId), target, null);
        run.Redirecting = false;
    }

    private void AdvanceRun(IntelligenceWorld brain, PoliceRun run, Car wagon)
    {
        var officer = neighbors[run.Officer];
        if (run is { Stage: PoliceStage.Approach or PoliceStage.Arrest, Incident.Kind: "arrest", People.Length: 1 } &&
            brain.Custody.Count + (waitingFight?.People.Length ?? 0) <= 2)
            CheckClosingTime(brain, run, officer);
        if (run is { Stage: <= PoliceStage.Arrest, Incident: not null }) HoldScene(run);
        var stand = VehicleDoorStand(wagon);
        switch (run.Stage)
        {
            case PoliceStage.Dispatch:
                PoliceOrder(officer, stand, "Heading to the police wagon.");
                if (!run.Held(AtPoliceMark(officer, stand), elapsed, 1)) return;
                // The officer may have walked several blocks since the call.
                // Recheck the curb reservation immediately before departing.
                var scene = run.Incident is { } e ? new Point(e.X, e.Z) : venues[0].Doorstep;
                var curb = run.Curb.CarId < 0 ? run.Curb : ResponseBay(scene);
                if (curb == null) return;
                run.Curb = curb;
                Embark(wagon, officer);
                wagon.Cruise = 4.75;
                PlanTrip(wagon, scene, curb);
                run.Begin(PoliceStage.Outward);
                break;
            case PoliceStage.Outward:
                if (run.Redirecting) RedirectPatrol(run, wagon);
                PoliceOrder(officer, run.Curb.Position, PoliceResponding ? "Driving to the fight." : "Driving to Ott’s Bar for closing patrol.");
                if (!Unload(wagon, run)) return;
                run.Begin(run.Redirecting ? PoliceStage.Dispatch : PoliceResponding ? PoliceStage.Approach : PoliceStage.Patrol);
                run.Redirecting = false;
                break;
            case PoliceStage.Patrol:
                PoliceOrder(officer, venues[0].Doorstep + new Point(1.1, .45), "Watching Ott’s Bar at closing time.");
                CheckClosingTime(brain, run, officer);
                if (!ClosingPatrol) run.Begin(PoliceStage.Boarding);
                break;
            case PoliceStage.Approach:
                PoliceOrder(officer, run.OfficerMark, "Approaching the disturbance.");
                if (officer.Position.Distance(run.OfficerMark) < 1.5) run.FootResponse = false;
                if (AtPoliceMark(officer, run.OfficerMark) && AtScene(run) &&
                    (run.Incident?.Kind != "fight" || ScenePhase(run) == FightPhase.Finished))
                    run.Begin(PoliceStage.Arrest);
                break;
            case PoliceStage.Arrest:
                PoliceOrder(officer, run.OfficerMark, "Making an arrest.", "arrest");
                var facing = run.Marks[0] - officer.Position;
                officer.Yaw = Math.Atan2(facing.X, facing.Z);
                if (run.Held(AtPoliceMark(officer, run.OfficerMark) && AtScene(run), elapsed, 3))
                    run.Begin(PoliceStage.Boarding);
                break;
            case PoliceStage.Boarding:
                var forward = new Point(Math.Sin(wagon.Yaw), Math.Cos(wagon.Yaw));
                var ready = true;
                for (int i = 0; i <= run.People.Length; i++)
                {
                    var walker = i == 0 ? officer : neighbors[run.People[i - 1]];
                    var target = stand + forward * (1 - i);
                    PoliceOrder(walker, target, i == 0 ? "Returning to the police wagon." : "Being escorted to the police wagon.",
                        i == 0 ? "" : "detained");
                    ready &= AtPoliceMark(walker, target);
                }
                if (!run.Held(ready, elapsed, 1.4)) return;
                Embark(wagon, officer);
                foreach (var id in run.People) Embark(wagon, neighbors[id]);
                PlanTrip(wagon, Desk, parkingBays[policeBase]);
                run.Begin(PoliceStage.Return);
                break;
            case PoliceStage.Return:
                PoliceOrder(officer, Desk, "Driving back to the police station.");
                foreach (var id in run.People) PoliceOrder(neighbors[id], Desk, "Riding to the station in police custody.");
                if (!Unload(wagon, run)) return;
                run.Begin(PoliceStage.Booking);
                break;
            case PoliceStage.Booking:
                PoliceOrder(officer, Desk, "Back at the station.", "worker", inside: true);
                foreach (var id in run.People)
                    PoliceOrder(neighbors[id], Desk, "Entering the station for booking.", "detained", inside: true);
                if (!InsideStation(officer) || run.People.Any(id => !InsideStation(neighbors[id]))) return;
                var term = run.Incident?.Kind == "fight" ? 4 : 2;
                foreach (var id in run.People)
                {
                    brain.Custody.Add(id, elapsed + term / TownHoursPerSecond);
                    brain.RecallSaturday(id, $"Booked at the police station for {term} hours.", new(), officer.Id);
                    PoliceOrder(neighbors[id], Desk, "Serving time in the station cells.", "prisoner", inside: true);
                }
                if (run.Incident != null) brain.ClosePoliceEvent(run.Incident, $"Booked at the station for {term} hours.");
                policeRun = null;
                break;
        }
    }

    private bool InsideStation(Neighbor n) => n.Node == policeDoor && n.VisitStage == "inside" && n.Aisle >= 1;

    private bool AtScene(PoliceRun run)
    {
        for (int i = 0; i < run.People.Length; i++)
            if (!AtPoliceMark(neighbors[run.People[i]], run.Marks[i], precise: run.Incident?.Kind == "fight")) return false;
        return true;
    }

    private static void Embark(Car wagon, Neighbor n)
    {
        ResetJourney(n);
        wagon.Occupants.Add(n.Id);
        n.VehicleId = wagon.Id;
        n.Position = wagon.Position;
        n.Yaw = wagon.Yaw;
    }

    private bool Unload(Car wagon, PoliceRun run)
    {
        if (wagon.Trip || wagon.CurrentBay < 0 || wagon.Velocity > .01 || elapsed < wagon.StayUntil) return false;
        var stand = VehicleDoorStand(wagon);
        var direction = parkingBays[wagon.CurrentBay].Direction;
        for (int i = 0; i < wagon.Occupants.Count; i++)
        {
            var exit = stand + direction * (1 - i);
            if (VehicleBlocksStep(exit, exit)) return false;
        }
        for (int i = 0; i < wagon.Occupants.Count; i++)
        {
            var n = neighbors[i == 0 ? run.Officer : run.People[i - 1]];
            ResetJourney(n);
            n.VehicleId = null;
            n.Position = stand + direction * (1 - i);
            n.Node = NearestWalkNode(n.Position);
        }
        wagon.Occupants.Clear();
        return true;
    }

    // A short final leg needs no return to a distant graph corner. The
    // normal pedestrian controller still owns every crossing and detour.
    private bool StepPolice(Neighbor n, AgentIntent intent, double dt)
    {
        if (!intent.Travelling)
        {
            if (n.Path.Count > 0 || n.Detour.Count > 0) ResetJourney(n);
            return false;
        }
        var goal = new Point(intent.DestinationX, intent.DestinationZ);
        var delta = goal - n.Position;
        if (delta.Length > 9 || !ClearScenePath(n.Position, goal)) return false;
        if (SkirtSleeper(n, goal, dt)) return true;
        if (n.Path.Count > 0 || n.Detour.Count > 0) ResetJourney(n);
        n.Position += delta.Normalized * Math.Min(delta.Length, dt * n.WalkingPace);
        n.Yaw = Math.Atan2(delta.X, delta.Z);
        n.Walking = true;
        n.State = intent.Narrative;
        return true;
    }

    private ActivityPose? PolicePose(Neighbor n)
    {
        if (n.VehicleId.HasValue) return null;
        if (n.Node == policeDoor && n.VisitStage == "inside")
        {
            if (intelligence!.Custody.ContainsKey(n.Id) || releasing.Contains(n.Id) ||
                policeRun is { Stage: PoliceStage.Booking } booking && Array.IndexOf(booking.People, n.Id) >= 0)
                return new("room/place-6", "prisoner", n.Position.X, n.Position.Z, n.Yaw, n.Aisle);
            if (n.Role == "officer") return new("room/place-6", "worker", n.Position.X, n.Position.Z, n.Yaw, n.Aisle);
        }
        var run = n.Id == BeatOfficer ? FootCall : waitingFight is { } waiting &&
            (Array.IndexOf(waiting.People, n.Id) >= 0 || waiting.Spectators.ContainsKey(n.Id)) ? waiting : policeRun;
        if (run?.Incident is not { } e || n.VisitStage.Length > 0 || n.Walking) return null;
        if (run.Spectators.TryGetValue(n.Id, out var mark))
            return AtPoliceMark(n, mark, precise: true) ? new($"{e.Id}/watch/{n.Id}", "spectator", n.Position.X, n.Position.Z,
                n.Yaw, Math.Clamp((elapsed - run.FightStart) / ExchangeDuration, 0, 1)) : null;
        var index = Array.IndexOf(run.People, n.Id);
        if (n.Id != run.Officer && n.Id != BeatOfficer && index < 0) return null;
        var pose = intelligence!.GetCurrentIntent(n.Id).Gesture;
        var age = elapsed - run.FightStart;
        var progress = pose switch
        {
            "fight" => age / ExchangeDuration,
            "knockout" or "standingback" => (age - ExchangeDuration) / KnockoutDuration,
            "recovering" => (age - ExchangeDuration - KnockoutDuration) / RecoveryDuration,
            "arrest" or "detained" when run.SecuredAt >= 0 => (elapsed - run.SecuredAt) / 3,
            "arrest" or "detained" => run.Stage == PoliceStage.Arrest && run.Ready >= 0 ? (elapsed - run.Ready) / 3 : 1,
            _ => -1
        };
        if (progress < -1e-8) return null;
        // Choreography uses the same two roles even when the other adult loses.
        if (pose == "fight") index = index == run.KnockedOut ? 1 : 0;
        return new($"{e.Id}/{index}", pose, n.Position.X, n.Position.Z, n.Yaw, Math.Clamp(progress, 0, 1));
    }

    private (string Title, Point Position, int? Car, int? Person, int? Partner) PoliceTarget(TownEvent e)
    {
        var run = waitingFight?.Incident == e ? waitingFight : policeRun;
        if (run == null || e != run.Incident) return (e.Title, new(e.X, e.Z), null, null, null);
        if (run.Stage == PoliceStage.Return) return ("Police wagon returning to the station", cars[Wagon].Position, Wagon, null, null);
        var title = run.Stage switch
        {
            PoliceStage.Arrest => "Making an arrest",
            PoliceStage.Boarding => "Walking to the police wagon",
            PoliceStage.Booking => "Booking at the police station",
            _ when run.SecuredAt >= 0 => "Both fighters detained · awaiting the wagon",
            _ when ScenePhase(run) == FightPhase.Down => $"{neighbors[run.People[run.KnockedOut]].Name} is knocked out",
            _ when ScenePhase(run) == FightPhase.Recovery => "Getting back on their feet",
            _ when ScenePhase(run) == FightPhase.Finished => "Police responding to a fight",
            _ => e.Title
        };
        var subject = neighbors[run.People[0]];
        return (title, subject.Position, null, subject.Id, run.People.Length == 2 ? run.People[1] : run.Officer);
    }

    private void RetirePoliceCall()
    {
        if (waitingFight != null) ReleaseSpectators(waitingFight, inactiveOnly: true);
        if (population <= BeatOfficer && FootCall is { } foot) foot.FootResponse = false;
        if (policeRun != null) ReleaseSpectators(policeRun, inactiveOnly: true);
        if (waitingFight is { } waiting && (Wagon >= traffic || waiting.People.Any(id => id >= population)))
        {
            ReleaseSpectators(waiting);
            intelligence!.ClosePoliceEvent(waiting.Incident!, "The patrol was stood down.");
            foreach (var id in waiting.People) intelligence.ReleaseDuty(id);
            waitingFight = null;
        }
        if (policeRun is not { } run || Wagon < traffic && run.Officer < population && run.People.All(id => id < population)) return;
        ReleaseSpectators(run);
        if (run.Incident != null) intelligence!.ClosePoliceEvent(run.Incident, "The patrol was stood down.");
        foreach (var id in run.People) intelligence!.ReleaseDuty(id);
        if (Wagon < traffic && run.Officer < population && !cars[Wagon].Pending &&
            run.Stage is PoliceStage.Outward or PoliceStage.Approach or PoliceStage.Arrest or PoliceStage.Boarding)
        {
            run.Incident = null;
            run.FootResponse = run.Redirecting = false;
            run.People = [];
            if (run.Stage != PoliceStage.Outward) run.Begin(PoliceStage.Boarding);
            return;
        }
        intelligence!.ReleaseDuty(run.Officer);
        if (cars[Wagon].CurrentBay >= 0 && cars[Wagon].CurrentBay != policeBase)
        {
            parkingBays[cars[Wagon].CurrentBay].CarId = -1;
            cars[Wagon].CurrentBay = -1;
            cars[Wagon].Pending = true;
        }
        policeRun = null;
    }

    private void ResetPolice()
    {
        waitingFight = null;
        releasing.Clear();
        if (policeRun != null)
        {
            var wagon = cars[Wagon];
            foreach (var rider in wagon.Occupants)
            {
                neighbors[rider].VehicleId = null;
                ArriveDuringClockJump(neighbors[rider], policeDoor);
            }
            wagon.Occupants.Clear();
            wagon.Trip = false;
            wagon.Pending = true;
            wagon.Passed.Clear();
            wagon.CurrentBay = wagon.TargetBay = -1;
            foreach (var bay in parkingBays.Where(b => b.CarId == Wagon)) bay.CarId = -1;
            policeRun = null;
        }
        beatStop = 0;
        foreach (var id in intelligence!.Custody.Keys)
            ArriveDuringClockJump(neighbors[id], policeDoor);
    }
}
