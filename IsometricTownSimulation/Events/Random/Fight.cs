using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Residents;
using IsometricTownSimulation.Services.Police;
using static IsometricTownSimulation.TownSimulation;

namespace IsometricTownSimulation.Events.Random;

/// <summary>
/// Starts a fight when two eligible residents have room on the pavement.
/// Guides spectators and passersby around the scene while the pair scuffles.
/// If no officer intervenes early, one fighter falls and recovers before
/// the police take both residents into custody.
/// </summary>
internal sealed class Fight(TownSimulation town)
{
    // Use the same elapsed town time as custody. A clock edit cannot restart
    // a fight, and a queued incident can finish before the wagon arrives.
    internal const double ExchangeDuration = .5 / TownHoursPerSecond;
    internal const double KnockoutDuration = .5 / TownHoursPerSecond;
    internal const double RecoveryDuration = 1.8;

    // Form a face-to-face scuffle on the pavement. If either resident
    // has a crossing, reservation, or a vehicle in the way, leave both alone.
    internal PoliceRun? TryStart(int a, int b, int officer)
    {
        var brain = town.Brain;
        bool Eligible(int id) => id >= 0 && id < town.Population && !town.Police.IsPoliceDuty(id) &&
            brain.Residents[id].Appearance!.Category != "child" &&
            town.Resident(id) is { Role: not ("officer" or "newsboy"), Crossing: false,
                State: not "Waiting to cross", VisitStage: "", VehicleId: null, CourtesyPoint: null } &&
            !town.Events.IsInspecting(id) && !town.Recovery.IsRecoveryDuty(id) && !town.Schedule.HasDuty(id) && !brain.Assigned(id);
        if (a == b || !Eligible(a) || !Eligible(b) || brain.Events.Count(e => !e.Resolved) >= 16) return null;
        var p = town.Resident(a).Position;
        var q = town.Resident(b).Position;
        if (p.Distance(q) > 4 || town.Courtesy.OnRoad(p) || town.Courtesy.OnRoad(q)) return null;
        if (FightSpace(p, q, (a + b + (int)town.Elapsed) & 1) is not { } space ||
            town.Police.ResponseBay(space.Center) is not { } curb) return null;
        brain.CommitFight(a, b);
        return new PoliceRun(officer, curb)
        {
            People = [a, b], Marks = [space.Left, space.Right], OfficerMark = space.Officer, KnockedOut = space.Down,
            Incident = brain.NotifyEvent("fight", $"Fight between {town.Resident(a).Name} and {town.Resident(b).Name}",
                space.Center.X, space.Center.Z, 3600)
        };
    }

    internal FightPhase Advance(PoliceRun run, bool together, bool officerAtMark)
    {
        if (run.FightStart < 0 && together) run.FightStart = town.Elapsed;
        if (run.SecuredAt < 0 && together && officerAtMark &&
            ScenePhase(run) is FightPhase.Exchange or FightPhase.Finished)
            run.SecuredAt = town.Elapsed;
        var phase = ScenePhase(run);
        GatherSpectators(run, phase);
        return phase;
    }

    internal FightPhase ScenePhase(PoliceRun run)
    {
        if (run.SecuredAt >= 0) return FightPhase.Finished;
        if (run.FightStart < 0 || run.Incident?.Kind != "fight") return FightPhase.Waiting;
        var age = town.Elapsed - run.FightStart + 1e-8;
        if (age < ExchangeDuration) return FightPhase.Exchange;
        if (age < ExchangeDuration + KnockoutDuration) return FightPhase.Down;
        return age < ExchangeDuration + KnockoutDuration + RecoveryDuration ? FightPhase.Recovery : FightPhase.Finished;
    }

    // The midpoint of two valid positions can be just inside a doorway or
    // kiosk. Let the pair take a step along the pavement to find clear space.
    private (Point Center, Point Left, Point Right, Point Officer, int Down)? FightSpace(Point p, Point q, int preferred)
    {
        var mid = (p + q) * .5;
        var along = p.Distance(q) < .01 ? new Point(1, 0) : (q - p).Normalized;
        var across = new Point(-along.Z, along.X);
        var axes = new[] { along, across, (along + across).Normalized, (along - across).Normalized };
        foreach (var center in new[] { mid, mid + across, mid - across, mid + along, mid - along,
            mid + across * 2, mid - across * 2, mid + along * 2, mid - along * 2 })
        foreach (var axis in axes)
        {
            var left = center - axis * .6;
            var right = center + axis * .6;
            if (!SceneGeometry.StandingRoom(left) || !SceneGeometry.StandingRoom(right) ||
                !town.SceneGeometry.ClearScenePath(p, left) || !town.SceneGeometry.ClearScenePath(q, right) || !town.SceneGeometry.ClearScenePath(left, right) ||
                town.Police.ArrestMark(center, axis) is not { } officer) continue;
            for (int i = 0; i < 2; i++)
            {
                var down = preferred ^ i;
                var end = center + axis * (down == 0 ? -1.95 : 1.95);
                if (SceneGeometry.StandingRoom(end) && town.SceneGeometry.ClearScenePath(center, end) && SceneGeometry.SceneClearance(center, end, officer) > .85)
                    return (center, left, right, officer, down);
            }
        }
        return null;
    }

    internal void ReleaseSpectators(PoliceRun run, bool inactiveOnly = false, bool cancelled = false)
    {
        foreach (var id in run.Spectators.Keys)
        {
            if (inactiveOnly && id < town.Population) continue;
            run.Spectators.Remove(id);
            town.Brain.ReleaseDuty(id, run, inactiveOnly || cancelled ? DecisionOutcome.Interrupted : DecisionOutcome.Completed,
                inactiveOnly || cancelled ? "The spectator left early." : "The fight ended and the crowd dispersed.");
        }
    }

    private void GatherSpectators(PoliceRun run, FightPhase phase)
    {
        if (phase is FightPhase.Recovery or FightPhase.Finished)
        {
            ReleaseSpectators(run);
            return;
        }
        var center = (run.Marks[0] + run.Marks[1]) * .5;
        if (phase == FightPhase.Exchange && run.Spectators.Count < 8 && town.Elapsed >= run.NextAudience)
        {
            run.NextAudience = town.Elapsed + 1;
            var brain = town.Brain;
            // Only invite walkers who can reach a free spot on this pavement.
            // Leave the officer a way in even on narrow storefront sidewalks.
            var aisle = center + (run.OfficerMark - center).Normalized * 2.8;
            foreach (var n in town.Society.NearbyResidents(center, 10).Where(n => n.Position.Distance(center) < 10)
                .OrderBy(n => n.Position.Distance(center)))
            {
                if (run.Spectators.Count == 8) break;
                if (n.Crossing || n.CourtesyPoint != null || n.State == "Waiting to cross" || n.VehicleId.HasValue ||
                    n.VisitStage != "" || n.Role == "newsboy" || !brain.CanAttend(n.Id) ||
                    brain.Residents[n.Id].Appearance?.Category == "child" || town.Schedule.HasDuty(n.Id) ||
                    town.Scheduled.IsDining(n.Id) || brain.GetCurrentIntent(n.Id).WantsVehicle) continue;
                Point? best = null;
                double shortest = 9;
                for (var i = 0; i < 16; i++)
                {
                    var angle = i * Math.PI / 8;
                    var mark = center + new Point(Math.Cos(angle), Math.Sin(angle)) * 2.8;
                    var distance = n.Position.Distance(mark);
                    if (distance >= shortest || mark.Distance(aisle) < 1.2 || !SceneGeometry.StandingRoom(mark) ||
                        run.Spectators.Values.Any(p => p.Distance(mark) < 1.15) ||
                        SceneGeometry.SceneClearance(n.Position, mark, center) + .001 < Math.Min(1.75, n.Position.Distance(center)) ||
                        !town.SceneGeometry.ClearScenePath(n.Position, mark) || !town.SceneGeometry.ClearScenePath(center, mark)) continue;
                    best = mark;
                    shortest = distance;
                }
                if (best.HasValue) run.Spectators.Add(n.Id, best.Value);
            }
        }
        foreach (var (id, mark) in run.Spectators)
        {
            var n = town.Resident(id);
            var facing = center - n.Position;
            n.Yaw = Math.Atan2(facing.X, facing.Z);
            town.Police.PoliceOrder(n, mark, phase == FightPhase.Down ? "Waiting for a neighbor to get up." : "Watching the fight.",
                "spectator", precise: true, operation: run);
        }
    }

    // Guide through traffic around the two actors without changing the
    // sidewalk graph. Already admitted crossings always have priority.
    internal bool AvoidFight(Resident n, Point target, double dt, PoliceRun? active, PoliceRun? queued) =>
        active is { FightStart: >= 0 } && AvoidFight(n, target, dt, active) ||
        queued is { FightStart: >= 0 } && AvoidFight(n, target, dt, queued);

    private bool AvoidFight(Resident n, Point target, double dt, PoliceRun run)
    {
        if (run.Stage > PoliceStage.Approach || run.Incident?.Kind != "fight" ||
            n.Id == run.Officer || n.Id == PoliceDispatch.BeatOfficer && run.FootResponse ||
            Array.IndexOf(run.People, n.Id) >= 0 || run.Spectators.ContainsKey(n.Id)) return false;
        var center = (run.Marks[0] + run.Marks[1]) * .5;
        var offset = n.Position - center;
        if (offset.Length > 3.1 || ScenePhase(run) == FightPhase.Finished ||
            SceneGeometry.SceneClearance(n.Position, target, center) >= Math.Min(1.85, offset.Length) - .001) return false;
        var forward = (target - n.Position).Normalized;
        var side = new Point(-forward.Z, forward.X);
        if (side.X * offset.X + side.Z * offset.Z < 0) side *= -1;
        for (var i = 0; i < 2 && target.Distance(center) > 1.85; i++, side *= -1)
        {
            var via = center + side * 2.35;
            if (!town.SceneGeometry.ClearScenePath(n.Position, via) ||
                SceneGeometry.SceneClearance(n.Position, via, center) < Math.Min(offset.Length, 1.55) - .001) continue;
            var step = via - n.Position;
            n.Walking = true;
            n.Position += step.Normalized * Math.Min(step.Length, dt * n.WalkingPace);
            n.Yaw = Math.Atan2(step.X, step.Z);
            n.State = "Walking around the fight";
            return true;
        }
        n.State = "Giving the fight room";
        n.Walking = false;
        return true;
    }
}
