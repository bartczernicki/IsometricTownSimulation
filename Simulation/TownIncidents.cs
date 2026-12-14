using Americana.Simulation.Intelligence;

namespace Americana.Simulation;

public sealed partial class TownSimulation
{
    private SeededRandom incidentRandom = null!, accidentRandom = null!;
    private double untilFire, untilAccident, retryFire;
    private readonly Dictionary<string, SocietyIncident> localIncidents = [];

    // Two independent renewal clocks count town hours at the selected frequency.
    // A due incident waits for a real crossing or an occupied building.
    private void UpdateIncidents()
    {
        if (impact != null && impact.Person.Id >= population) FinishImpact();
        if (fire != null) StepFire();
        if (cognitiveEvents <= 0) { lateCar = null; return; }
        var step = FixedStep * TownHoursPerSecond * cognitiveEvents;
        if (population > 0) untilFire = Math.Max(0, untilFire - step);
        // Sparse overnight traffic can defer a crossing. Carry at most one
        // interval into the morning, keeping a gap between actual impacts.
        if (traffic > 0 && population > 0) untilAccident = Math.Max(-24, untilAccident - step);
        if (untilFire <= 0 && fire == null && elapsed >= retryFire)
        {
            if (TryStartFire()) untilFire = incidentRandom.Between(14, 34);
            retryFire = elapsed + 5;
        }
        if (lateCar != null && (elapsed >= brakeAt || !lateWalker!.Crossing ||
            lateCar.Id >= traffic || lateWalker.Id >= population || !lateCar.Trip)) lateCar = null;
    }

    private void ResetIncidents()
    {
        if (impact != null) FinishImpact();
        if (fire != null) EndFire();
        localIncidents.Clear();
        lateCar = null;
        retryFire = 0;
    }

    private void SceneEvent(string kind, string title, Point position, double start, bool done = false)
    {
        localIncidents[kind] = new($"event-{kind}-{start:R}", kind, null, done, done ? title : "",
            start, done ? elapsed : double.MaxValue, title, position.X, position.Z);
    }

    private sealed record Impact(Neighbor Person, Car Driver, Point From, Point Direction, double Speed, double Start);
    private Impact? impact;
    private Car? lateCar;
    private Neighbor? lateWalker;
    private double brakeAt;
    private bool DelayedBrake(Car c, Neighbor n) => c == lateCar && n == lateWalker;

    // Only one actual conflicting pair can miss the normal yield. The last
    // hull test still requires physical contact, and checks every other body.
    private void CheckApproach(Car c, Stop stop)
    {
        if (untilAccident > 0 || cognitiveEvents <= 0 || impact != null || lateCar != null) return;
        var localVan = c.Kind == "delivery" && c.Id < FirstVisitor && c.Id != Wrecker;
        if (!localVan && c.Kind is not ("sedan" or "taxi")) return;
        if (c.Id < FirstVisitor && c.Occupants.Count == 0 || c.CurrentBay >= 0 ||
            !SignalAllows(stop) || JunctionBlocked(c, stop) || !HasExitRoom(c, stop)) return;
        var forward = new Point(Math.Sin(c.Yaw), Math.Cos(c.Yaw));
        foreach (var n in NearbyResidents(c.Position, 8))
        {
            if (!n.Crossing || n.Node / 4 != stop.Node || n.ReturningToCurb || n.Path.Count == 0 ||
                n.Id == DogOwner || duties.ContainsKey(n.Id) || IsPoliceDuty(n.Id) || TownStaff.Roster.ContainsKey(n.Id) ||
                intelligence!.Residents[n.Id].Appearance!.Category == "child") continue;
            var delta = n.Position - c.Position;
            var gap = delta.X * forward.X + delta.Z * forward.Z - (localVan ? 2.21 : 2.25);
            if (gap < 0 || gap > 4.5) continue;
            // Include cars that have slowed at the line. A mistaken restart
            // can reach the crosswalk even when the initial speed is zero.
            const double acceleration = 2.3;
            var seconds = Math.Max(gap / c.Cruise,
                (Math.Sqrt(c.Velocity * c.Velocity + 2 * acceleration * gap) - c.Velocity) / acceleration);
            if (seconds > 1.75) continue;
            var next = delta + (walks[n.Path[0]].Position - n.Position).Normalized * (seconds * n.WalkingPace);
            if (Math.Abs(next.X * forward.Z - next.Z * forward.X) > 1.08) continue;
            lateCar = c;
            lateWalker = n;
            brakeAt = elapsed + seconds + .35;
            break;
        }
    }

    private void StartImpact(Car c, Neighbor n)
    {
        var direction = new Point(Math.Sin(c.Yaw), Math.Cos(c.Yaw));
        impact = new(n, c, n.Position, direction, c.Velocity, elapsed);
        SceneEvent("accident", $"{n.Name} was struck in a crosswalk", n.Position, elapsed);
        lateCar = null;
        untilAccident = Math.Max(3, untilAccident + accidentRandom.Between(18, 30));
        c.Velocity = 0;
        c.Status = "Stopped after a pedestrian accident";
        n.Yaw = c.Yaw + Math.PI;
        n.Walking = false;
        n.State = "Knocked down in the crosswalk";
        intelligence!.Assign(n.Id, new("accident", n.State, n.Position.X, n.Position.Z, false, false,
            false, null, null, null, "knockout", elapsed + 34, []));
    }

    // An impulse along the bonnet, ballistic flight and a short decelerating slide.
    private static double FlightTime(Impact hit) => .38 + hit.Speed * .055;
    private void MoveImpact(Impact hit)
    {
        var n = hit.Person;
        var age = elapsed - hit.Start;
        var flight = FlightTime(hit);
        var slide = Math.Clamp((age - flight) / .44, 0, 1);
        var distance = hit.Speed * .68 * (Math.Min(age, flight) + .22 * (2 * slide - slide * slide));
        var next = hit.From + hit.Direction * distance;
        if (!VehicleBlocksStep(n.Position, next, hit.Driver)) n.Position = next;
        n.Walking = false;
        n.State = age < flight ? "Knocked down in the crosswalk" : age < flight + KnockoutDuration ?
            "Dazed after a collision" : "Getting back up";
        if (age >= flight + KnockoutDuration + RecoveryDuration) FinishImpact();
    }

    private ActivityPose ImpactPose(Impact hit)
    {
        var t = elapsed - hit.Start;
        var flight = FlightTime(hit);
        var n = hit.Person;
        var down = t - flight;
        return new($"accident/{n.Id}", t < flight ? "impact" : down < KnockoutDuration ? "knockout" : "recovering",
            n.Position.X, n.Position.Z, n.Yaw, t < flight ? t / flight : down < KnockoutDuration ?
            down / KnockoutDuration : Math.Clamp((down - KnockoutDuration) / RecoveryDuration, 0, 1));
    }

    private void FinishImpact()
    {
        var hit = impact!;
        var n = hit.Person;
        intelligence!.ReleaseDuty(n.Id);
        SceneEvent("accident", $"{n.Name} is back on their feet", n.Position, hit.Start, true);
        // Keep the original path so the walker finishes crossing before replanning.
        impact = null;
    }
}
