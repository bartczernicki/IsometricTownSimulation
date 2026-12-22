using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Residents;
using IsometricTownSimulation.Services.Police;

namespace IsometricTownSimulation;

public sealed partial class TownSimulation
{
    internal void CheckPolice()
    {
        static void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }
        var brain = intelligence!;
        var wagon = cars[Wagon];
        Configure("eventFrequency", 0);
        Configure("time", 10);
        Configure("traffic", 8);
        Configure("people", 96);
        Advance(0);
        Check(wagon.CurrentBay == policeBase && wagon.OwnerId == 81, "The station must have one dedicated wagon");
        Check(Officers.Count(OnShift) == 2 && OnShift(DeskOfficer) && OnShift(BeatOfficer), "Day roster");
        // Start on the open path clear of the fountain and flower beds.
        var pair = PrepareFighters(new(-2.4, 6.6));
        var bystanders = PrepareFighters(new(-4.7, 7.55), pair[1].Id + 1);
        // A call at the far end of the district can still reach a knockout.
        foreach (var officer in new[] { DeskOfficer, BeatOfficer })
        {
            var n = neighbors[officer];
            ResetJourney(n);
            n.VisitStage = "";
            n.Position = new(14.9, officer == DeskOfficer ? 104.9 : 95.1);
            n.Node = NearestWalkNode(n.Position);
        }
        DispatchFight(pair[0].Id, pair[1].Id, DeskOfficer);
        var call = policeRun ?? throw new Exception("Eligible pair ignored");
        var incident = call.Incident!;
        var stages = new HashSet<PoliceStage>();
        var poses = new HashSet<string>();
        var watchers = new HashSet<int>();
        var downAt = -1.0;
        var recoveredAt = -1.0;
        for (int k = 0; k < 2200 && !incident.Resolved; k++)
        {
            var frame = Advance(.2);
            if (k % 5 == 0) SocietyChecks.VerifyFootprints(frame);
            foreach (var spectator in frame.Neighbors.Where(n => n.Interaction?.Kind == "spectator"))
            {
                watchers.Add(spectator.Id);
                var position = new Point(spectator.X, spectator.Z);
                var center = new Point(incident.X, incident.Z);
                Check(position.Distance(center) is > 2.4 and < 3.2 && !OnRoad(position) &&
                    spectator.Appearance?.Category != "child", "Unsafe spectator spot");
            }
            Check(call.Spectators.Count <= 8, "Overcrowded fight");
            var knocked = frame.Neighbors.Where(n => n.Interaction?.Kind == "knockout").ToArray();
            if (knocked.Length > 0)
            {
                Check(knocked.Length == 1 && knocked[0].Id == call.People[call.KnockedOut] &&
                    call.Stage <= PoliceStage.Approach && knocked[0].VehicleId == null, "Invalid knockout");
                if (downAt < 0)
                {
                    downAt = frame.Elapsed;
                    Check(Math.Abs((downAt - call.FightStart) * TownHoursPerSecond - .5) < .004, "Fight length");
                    Configure("paused", true);
                    Check(Advance(.25).Neighbors[knocked[0].Id].Interaction == knocked[0].Interaction, "Knockout changed while paused");
                    Configure("paused", false);
                }
            }
            if (recoveredAt < 0 && frame.Neighbors.Any(n => n.Interaction?.Kind == "recovering"))
            {
                recoveredAt = frame.Elapsed;
                Check(Math.Abs((recoveredAt - downAt) * TownHoursPerSecond - .5) < .004, "Knockout length");
                Check(call.Spectators.Count == 0, "Spectators remained on duty");
            }
            stages.Add(call.Stage);
            foreach (var id in call.People.Append(call.Officer))
            {
                if (frame.Neighbors[id].Interaction is { } interaction) poses.Add(interaction.Kind);
                Check(wagon.Occupants.Contains(id) == (neighbors[id].VehicleId == Wagon), "Occupants disagree with the wagon");
                if (wagon.Occupants.Contains(id)) Check(wagon.Position == neighbors[id].Position, "Rider separated from wagon");
            }
            if (call.Stage == PoliceStage.Return)
            {
                Check(wagon.Occupants.Count == 3 && wagon.Occupants.Contains(call.Officer), "Both residents must ride with the officer");
                Check(Moments().Single(m => m.Id == incident.Id).Car == Wagon, "The return shortcut must follow the wagon");
            }
            if (k == 10)
            {
                var shot = PauseForMoment(incident.Id);
                Check(shot != null && Advance(.25).Elapsed == frame.Elapsed, "A live police incident should pause the town");
                Configure("paused", false);
            }
        }
        Check(incident.Resolved && brain.Custody.Count == 2 && wagon.CurrentBay == policeBase, $"Intake failed at {call.Stage}");
        Check(stages.IsSupersetOf([PoliceStage.Dispatch, PoliceStage.Outward, PoliceStage.Approach, PoliceStage.Arrest,
            PoliceStage.Boarding, PoliceStage.Return, PoliceStage.Booking]), "A response step was skipped");
        Check(poses.IsSupersetOf(["fight", "knockout", "standingback", "recovering", "arrest", "detained", "prisoner"]), "Police activity poses");
        Check(bystanders.All(n => watchers.Contains(n.Id)), "Free adults did not make space around the fight");
        Check(PauseForMoment(incident.Id) == null, "Resolved call still selectable");
        var saved = ExportMemory();
        var loaded = new TownSimulation(1946, true);
        loaded.ImportMemory(saved);
        loaded.Configure("paused", true);
        loaded.Configure("time", 1);
        var jailed = loaded.Advance(.35);
        Check(pair.All(n => jailed.Neighbors[n.Id].Interaction is { Kind: "prisoner" }), "Jail restore after time change");
        var until = brain.Custody.First().Value;
        Check(Math.Abs(until - elapsed - 4 / TownHoursPerSecond) < .21, "Jail duration started before arrival");
        loaded.Configure("paused", false);
        while (loaded.elapsed < until - .3) loaded.Advance(.2);
        Check(loaded.intelligence!.Custody.Count == 2, "Early release");
        loaded.Advance(.35);
        Check(loaded.intelligence.Custody.Count == 0, "Sentence did not expire on elapsed time");
        Check(pair.All(n => loaded.GetActivity(n.Id) is { Kind: "prisoner", Progress: < 1 }), "Missing walk out of the cells");
        for (int i = 0; i < 30; i++) loaded.Advance(.2);
        Check(pair.All(n => !loaded.InsideStation(loaded.neighbors[n.Id])), "Released residents did not leave");
        Console.WriteLine("PASS · fight, dispatch, arrest, transport, custody and release");
        // Both drinkers in the two-seat fixture must be awake for booking.
        new TownSimulation(2046, true).CheckClosingPatrol();
        new TownSimulation(1946, true).CheckEveningPatrol();
        new TownSimulation(2046, true).CheckPoliceQueue();
        new TownSimulation(1946, true).CheckPatrolPriority();
        new TownSimulation(1946, true).CheckImmediateResponse();
        new TownSimulation(1946, true).CheckPatrolDiversion();
    }

    private void CheckPatrolDiversion()
    {
        Configure("eventFrequency", 0);
        Configure("time", 21);
        Configure("people", 96);
        Configure("traffic", 8);
        var wagon = cars[Wagon];
        while (elapsed < 90 && !(wagon.Trip && wagon.CurrentBay < 0)) Advance(.1);
        if (policeRun is not { Incident: null, Stage: PoliceStage.Outward } || !wagon.Trip)
            throw new Exception("Missing moving closing patrol");
        var pair = PrepareFighters(new(-1.2, 4));
        var position = wagon.Position;
        DispatchFight(pair[0].Id, pair[1].Id, NightOfficer);
        if (waitingFight == null) throw new Exception($"Test pair ineligible: {pair[0].Id} {pair[0].State}, {pair[1].Id} {pair[1].State}");
        Advance(.1);
        if (policeRun is not { Incident.Kind: "fight" } call || waitingFight != null ||
            wagon.Position.Distance(position) > .5 || !wagon.Occupants.Contains(NightOfficer))
            throw new Exception($"Moving patrol missed call at {policeRun.Stage}, moved {wagon.Position.Distance(position):F2} with {wagon.Occupants.Count} on board");
        while (elapsed < 420 && !call.Incident.Resolved) Advance(.2);
        if (!pair.All(p => intelligence!.Custody.ContainsKey(p.Id))) throw new Exception("Diverted patrol failed to book both fighters");
        Console.WriteLine("PASS · moving patrol diverted and booked both fighters");
    }

    private void CheckImmediateResponse()
    {
        Configure("eventFrequency", 0);
        Configure("time", 10);
        Configure("traffic", 8);
        Configure("people", 96);
        Advance(0);
        var pair = PrepareFighters(new(-2.4, 6.6));
        var beat = neighbors[BeatOfficer];
        ResetJourney(beat);
        beat.VisitStage = "";
        beat.Position = new(-2, 9.3);
        beat.Node = NearestWalkNode(beat.Position);
        DispatchFight(pair[0].Id, pair[1].Id, DeskOfficer);
        var call = policeRun!;
        Advance(.1);
        if (FootCall != call || !PoliceResponding || !beat.Walking) throw new Exception("Late dispatch");
        var detained = false;
        while (elapsed < 440 && !call.Incident!.Resolved)
        {
            var state = Advance(.2);
            if (pair.Any(p => state.Neighbors[p.Id].Interaction?.Kind == "knockout"))
                throw new Exception("The fight continued after intervention");
            if (call.SecuredAt >= 0 && call.Stage < PoliceStage.Approach && call.Spectators.Count == 0 &&
                pair.All(p => state.Neighbors[p.Id].Interaction?.Kind == "detained")) detained = true;
        }
        if (!detained || call.SecuredAt is < 0 or >= 10 || !pair.All(p => intelligence!.Custody.ContainsKey(p.Id)))
            throw new Exception($"Missed immediate intervention or booking at {call.SecuredAt}, {call.Stage}");
        Console.WriteLine("PASS · beat officer intervened before knockout, wagon transported both fighters");
    }

    private Resident[] PrepareFighters(Point first, int from = 16)
    {
        var pair = neighbors.Skip(from).Take(population - from).Where(n => intelligence!.Residents[n.Id].Appearance!.Category != "child" &&
            intelligence.CanAttend(n.Id) && !n.VehicleId.HasValue && !n.Crossing && !duties.ContainsKey(n.Id) &&
            n.State != "Waiting to cross" && n.CourtesyPoint == null && !IsRecoveryDuty(n.Id)).Take(2).ToArray();
        for (int i = 0; i < pair.Length; i++)
        {
            var n = pair[i];
            ResetJourney(n);
            n.VisitStage = "";
            n.Position = first + new Point(i * 1.2, 0);
            n.Node = NearestWalkNode(n.Position);
        }
        RebuildSpatialIndex();
        return pair;
    }

    private void CheckPoliceQueue()
    {
        Configure("eventFrequency", 0);
        Configure("time", 11);
        Configure("traffic", 2);
        Configure("people", 75);
        Advance(0);
        var first = PrepareFighters(new(11.8, 37.9));
        var second = PrepareFighters(new(-1.2, 4), first[1].Id + 1);
        DispatchFight(first[0].Id, first[1].Id, DeskOfficer);
        var conflict = policeRun?.Incident ?? throw new Exception("Station fight missed");
        Advance(.2);
        DispatchFight(second[0].Id, second[1].Id, DeskOfficer);
        var queued = waitingFight?.Incident ?? throw new Exception("Second fight lost while the wagon was busy");
        while (elapsed < 500 && !(policeRun?.Incident == queued && policeRun.Stage == PoliceStage.Return))
            Advance(.2);
        if (!conflict.Resolved || policeRun?.Incident != queued || cars[Wagon].Occupants.Count != 3)
            throw new Exception($"Police call did not advance through the queue. Current phase {policeRun?.Stage}");
        Configure("paused", true);
        Configure("people", 15);
        Configure("traffic", 0);
        var after = Advance(0);
        if (PoliceResponding || !queued.Resolved || cars[Wagon].Occupants.Count > 0 ||
            neighbors.Any(n => n.VehicleId == Wagon) || after.Moments!.Any(m => m.Id == queued.Id))
            throw new Exception("Orphaned police activity after shrinking the population");
        Configure("traffic", 2);
        Advance(0);
        if (cars[Wagon].CurrentBay != policeBase) throw new Exception("Wagon lost its station bay after reactivation");
        Console.WriteLine("PASS · station call, queue, density change and reactivation");
    }

    private void CheckPatrolPriority()
    {
        Configure("eventFrequency", 0);
        Configure("time", 21);
        Advance(.05);
        if (policeRun is not { Stage: PoliceStage.Dispatch, Incident: null }) throw new Exception("No closing patrol");
        var pair = PrepareFighters(new(-1.2, 4));
        DispatchFight(pair[0].Id, pair[1].Id, NightOfficer);
        Advance(.1);
        if (policeRun is not { Incident.Kind: "fight", Officer: NightOfficer } || waitingFight != null)
            throw new Exception("The routine closing patrol took priority over an active fight");
        Configure("time", 7);
        Advance(.1);
        if (Officers.Count(OnShift) != 2 || !OnShift(BeatOfficer) || !OnShift(NightOfficer))
            throw new Exception("A shift change must preserve the driver and the two daytime posts");
        Console.WriteLine("PASS · active fight takes precedence over a routine closing patrol");
    }

    private void CheckEveningPatrol()
    {
        Configure("eventFrequency", 0);
        Configure("speed", 4);
        Configure("time", 2);
        for (int i = 0; i < 170; i++)
        {
            Advance(.25);
            if (PoliceResponding || intelligence!.Custody.Count != 0)
                throw new Exception("Seeking to closing time must not invent completed drinks");
        }
        Configure(BarClosing, true);
        var closing = Advance(0).Moments!.Single(m => m.Kind == BarClosing);
        for (int i = 0; i < 140; i++)
        {
            Advance(.25);
            if (PoliceResponding || intelligence!.Custody.Count != 0 ||
                duties.Values.Any(d => d.WalkHome is { Staged: true, CompletedRounds: > 0 }))
                throw new Exception("The bulletin shortcut invented rounds or an arrest.");
        }
        if (!GetIncidents().Any(m => m.Id == closing.Id && m.Resolved))
            throw new Exception("The staged crowd did not clear the bar during patrol.");

        // Follow an ordinary evening, with no further edits to the clock.
        var evening = new TownSimulation(1946, true);
        evening.Configure("eventFrequency", 0);
        evening.Configure("time", 20);
        evening.Configure("speed", 4);
        evening.Configure("dayCycle", true);
        var served = new HashSet<int>();
        var severe = new HashSet<int>();
        for (int i = 0; i < 6.5 / TownHoursPerSecond; i++)
        {
            var frame = evening.Advance(.25);
            foreach (var d in evening.duties.Values)
            {
                if (d.Visit?.Drinks == 3) served.Add(d.Actor);
                if (d.Visit is { SleepDuration: > 0 } || d.WalkHome is { Severe: true }) severe.Add(d.Actor);
            }
            if (evening.policeRun is not { Incident.Kind: "arrest" } run) continue;
            if (frame.Time is < 2 or >= 2.5 || run.Officer != NightOfficer || run.People.Length == 0 ||
                run.People.Any(id => !served.Contains(id) || severe.Contains(id) ||
                    evening.neighbors[id].Position.Distance(evening.neighbors[NightOfficer].Position) > 5.1))
                throw new Exception("Closing arrest without a nearby officer or three completed rounds");
            Console.WriteLine("PASS · closing encounter on a moving clock and no arrest on a direct clock jump");
            return;
        }
        throw new Exception("No closing encounter on the moving clock");
    }

    private void CheckClosingPatrol()
    {
        Configure("eventFrequency", 0);
        Configure("time", 0);
        var wagon = cars[Wagon];
        var served = new HashSet<int>();
        var severe = new HashSet<int>();
        var lastRound = false;
        var closing = false;
        var transported = false;
        for (var tick = 0; tick < 3000; tick++)
        {
            var s = Advance(.2);
            if (tick % 25 == 0) SocietyChecks.VerifyFootprints(s);
            if (!closing && (PoliceResponding || !OnShift(NightOfficer) || OnShift(DeskOfficer) || OnShift(BeatOfficer)))
                throw new InvalidOperationException("Incorrect night shift or premature arrest");
            // Refill the last two stools together, then observe every round.
            // Editing the clock alone cannot credit even one of the drinks.
            if (!lastRound && policeRun?.Stage == PoliceStage.Patrol &&
                neighbors[NightOfficer].Position.Distance(venues[0].Doorstep) < 2)
            {
                Configure("time", 11);
                Advance(0);
                Configure("time", 1.98);
                Advance(0);
                lastRound = true;
                continue;
            }
            if (lastRound && !closing)
            {
                foreach (var d in duties.Values.Where(d => d.Visit?.Drinks == 3)) served.Add(d.Actor);
                if (served.Count < 2) continue;
                Configure("dayCycle", true);
                closing = true;
            }
            foreach (var d in duties.Values)
                if (d.Visit is { SleepDuration: > 0 } || d.WalkHome is { Severe: true }) severe.Add(d.Actor);
            if (policeRun?.Incident != null && policeRun.People.Any(id => !served.Contains(id) || severe.Contains(id)))
                throw new Exception("An unserved or severely unwell resident was detained");
            if (policeRun is { Incident.Kind: "arrest", Stage: PoliceStage.Return } run)
                transported |= wagon.Occupants.SetEquals(run.People.Append(NightOfficer));
            if (intelligence!.Custody.Count > 0)
            {
                if (!transported || intelligence.Custody.Count is < 1 or > 2 || intelligence.Custody.Any(entry => !served.Contains(entry.Key) ||
                    Math.Abs(entry.Value - elapsed - 2 / TownHoursPerSecond) > .21))
                    throw new Exception("Invalid Ott’s Bar booking");
                Console.WriteLine("PASS · night shift, real drinks, closing patrol and two-hour booking");
                return;
            }
        }
        throw new Exception($"Closing patrol failed at {policeRun?.Stage} after closing={closing}");
    }
}
