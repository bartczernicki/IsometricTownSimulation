namespace Americana.Simulation;

public sealed partial class TownSimulation
{
    // Use the same elapsed town time as custody. A clock edit cannot restart
    // a fight, and a queued incident can finish before the wagon arrives.
    private const double ExchangeDuration = .5 / TownHoursPerSecond;
    private const double KnockoutDuration = .5 / TownHoursPerSecond;
    private const double RecoveryDuration = 1.8;
    private static readonly Point[] FlowerBeds =
        [new(-8, -10), new(7.2, 10), new(-9.9, 8.1), new(4, -6), new(3.5, 10), new(-4.3, 10)];
    private static readonly TownLayout.ActivitySlot[] BenchSeats = TownLayout.ActivitySlots.Values
        .SelectMany(seats => seats).Where(s => s.Id.StartsWith("bench-", StringComparison.Ordinal)).ToArray();
    private enum FightPhase { Waiting, Exchange, Down, Recovery, Finished }

    private FightPhase ScenePhase(PoliceRun run)
    {
        if (run.SecuredAt >= 0) return FightPhase.Finished;
        if (run.FightStart < 0 || run.Incident?.Kind != "fight") return FightPhase.Waiting;
        var age = elapsed - run.FightStart + 1e-8;
        if (age < ExchangeDuration) return FightPhase.Exchange;
        if (age < ExchangeDuration + KnockoutDuration) return FightPhase.Down;
        return age < ExchangeDuration + KnockoutDuration + RecoveryDuration ? FightPhase.Recovery : FightPhase.Finished;
    }

    private bool ClearScenePath(Point start, Point end)
    {
        if (CrossesRoad(start, end) || !WalkingBodyClear(start, end, NearbyCars(start, 13))) return false;
        foreach (var wall in TownLayout.Obstacles)
        {
            var center = new Point((wall.MinX + wall.MaxX) / 2, (wall.MinZ + wall.MaxZ) / 2);
            if (SegmentRectangle(start - center, end - center,
                (wall.MaxX - wall.MinX) / 2 - .01, (wall.MaxZ - wall.MinZ) / 2 - .01)) return false;
        }
        return true;
    }

    // The square's furniture is outside the vehicle collision map.
    private static bool StandingRoom(Point mark)
    {
        if (Math.Abs(mark.X) > 15 || Math.Abs(mark.Z) > 15) return true;
        if (mark.Distance(new(2, 1.5)) < 3.85 || mark.Distance(Bandstand) < 2.55 ||
            Math.Abs(mark.X + 7) < 2.7 && Math.Abs(mark.Z + 6) < 2.7) return false;
        foreach (var bed in FlowerBeds)
            if (Math.Abs(mark.X - bed.X) < 2 && Math.Abs(mark.Z - bed.Z) < 1.15) return false;
        foreach (var seat in BenchSeats)
            if (mark.Distance(new(seat.X, seat.Z)) < 1) return false;
        return true;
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
            if (!StandingRoom(left) || !StandingRoom(right) ||
                !ClearScenePath(p, left) || !ClearScenePath(q, right) || !ClearScenePath(left, right) ||
                ArrestMark(center, axis) is not { } officer) continue;
            for (int i = 0; i < 2; i++)
            {
                var down = preferred ^ i;
                var end = center + axis * (down == 0 ? -1.95 : 1.95);
                if (StandingRoom(end) && ClearScenePath(center, end) && SceneClearance(center, end, officer) > .85)
                    return (center, left, right, officer, down);
            }
        }
        return null;
    }

    private void ReleaseSpectators(PoliceRun run, bool inactiveOnly = false)
    {
        foreach (var id in run.Spectators.Keys)
        {
            if (inactiveOnly && id < population) continue;
            run.Spectators.Remove(id);
            intelligence!.ReleaseDuty(id);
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
        if (phase == FightPhase.Exchange && run.Spectators.Count < 8 && elapsed >= run.NextAudience)
        {
            run.NextAudience = elapsed + 1;
            var brain = intelligence!;
            // Only invite walkers who can reach a free spot on this pavement.
            // Leave the officer a way in even on narrow storefront sidewalks.
            var aisle = center + (run.OfficerMark - center).Normalized * 2.8;
            foreach (var n in NearbyResidents(center, 10).Where(n => n.Position.Distance(center) < 10)
                .OrderBy(n => n.Position.Distance(center)))
            {
                if (run.Spectators.Count == 8) break;
                if (n.Crossing || n.CourtesyPoint != null || n.State == "Waiting to cross" || n.VehicleId.HasValue ||
                    n.VisitStage != "" || n.Role == "newsboy" || !brain.CanAttend(n.Id) ||
                    brain.Residents[n.Id].Appearance?.Category == "child" || duties.ContainsKey(n.Id) ||
                    diners.ContainsKey(n.Id) || brain.GetCurrentIntent(n.Id).WantsVehicle) continue;
                Point? best = null;
                double shortest = 9;
                for (var i = 0; i < 16; i++)
                {
                    var angle = i * Math.PI / 8;
                    var mark = center + new Point(Math.Cos(angle), Math.Sin(angle)) * 2.8;
                    var distance = n.Position.Distance(mark);
                    if (distance >= shortest || mark.Distance(aisle) < 1.2 || !StandingRoom(mark) ||
                        run.Spectators.Values.Any(p => p.Distance(mark) < 1.15) ||
                        SceneClearance(n.Position, mark, center) + .001 < Math.Min(1.75, n.Position.Distance(center)) ||
                        !ClearScenePath(n.Position, mark) || !ClearScenePath(center, mark)) continue;
                    best = mark;
                    shortest = distance;
                }
                if (best.HasValue) run.Spectators.Add(n.Id, best.Value);
            }
        }
        foreach (var (id, mark) in run.Spectators)
        {
            var n = neighbors[id];
            var facing = center - n.Position;
            n.Yaw = Math.Atan2(facing.X, facing.Z);
            PoliceOrder(n, mark, phase == FightPhase.Down ? "Waiting for a neighbor to get up." : "Watching the fight.",
                "spectator", precise: true);
        }
    }

    private static double SceneClearance(Point from, Point to, Point center)
    {
        var d = to - from;
        var c = center - from;
        var t = (c.X * d.X + c.Z * d.Z) / Math.Max(.0001, d.X * d.X + d.Z * d.Z);
        return center.Distance(from + d * Math.Clamp(t, 0, 1));
    }

    // Guide through traffic around the two actors without changing the
    // sidewalk graph. Already admitted crossings always have priority.
    private bool AvoidFight(Neighbor n, Point target, double dt) =>
        policeRun is { FightStart: >= 0 } run && AvoidFight(n, target, dt, run) ||
        waitingFight is { FightStart: >= 0 } queued && AvoidFight(n, target, dt, queued);

    private bool AvoidFight(Neighbor n, Point target, double dt, PoliceRun run)
    {
        if (run.Stage > PoliceStage.Approach || run.Incident?.Kind != "fight" ||
            n.Id == run.Officer || n.Id == BeatOfficer && run.FootResponse ||
            Array.IndexOf(run.People, n.Id) >= 0 || run.Spectators.ContainsKey(n.Id)) return false;
        var center = (run.Marks[0] + run.Marks[1]) * .5;
        var offset = n.Position - center;
        if (offset.Length > 3.1 || ScenePhase(run) == FightPhase.Finished ||
            SceneClearance(n.Position, target, center) >= Math.Min(1.85, offset.Length) - .001) return false;
        var forward = (target - n.Position).Normalized;
        var side = new Point(-forward.Z, forward.X);
        if (side.X * offset.X + side.Z * offset.Z < 0) side *= -1;
        for (var i = 0; i < 2 && target.Distance(center) > 1.85; i++, side *= -1)
        {
            var via = center + side * 2.35;
            if (!ClearScenePath(n.Position, via) ||
                SceneClearance(n.Position, via, center) < Math.Min(offset.Length, 1.55) - .001) continue;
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
