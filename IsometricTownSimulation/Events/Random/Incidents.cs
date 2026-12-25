using IsometricTownSimulation.Activities;
using IsometricTownSimulation.Animals;
using IsometricTownSimulation.Employment;
using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Residents;
using IsometricTownSimulation.Transportation.Recovery;
using IsometricTownSimulation.Transportation.Roads;
using IsometricTownSimulation.Transportation.Vehicles;
using static IsometricTownSimulation.TownSimulation;

namespace IsometricTownSimulation.Events.Random;

/// <summary>
/// Schedules apartment fires and pedestrian accidents on independent random clocks.
/// A late brake can lead to a collision at a crossing. The driver stops while the
/// pedestrian recovers, and the bulletin records the outcome of each incident.
/// </summary>
internal sealed class Incidents
{
    private readonly TownSimulation town;
    private readonly SeededRandom fireRandom, accidentRandom;
    private double untilFire, untilAccident, retryFire;
    private readonly Dictionary<string, SocietyIncident> localIncidents = [];
    private Car? lateCar;
    private Resident? lateWalker;
    private double brakeAt;

    internal Fire Fire { get; }
    internal Impact? Collision { get; private set; }
    internal bool HasLateDriver => lateCar != null;
    internal IEnumerable<SocietyIncident> Bulletin => localIncidents.Values;

    /// <summary>
    /// Initializes separate random streams and countdowns for fires and pedestrian accidents.
    /// </summary>
    /// <param name="town">The town whose residents, vehicles and bulletin participate in incidents.</param>
    /// <param name="seed">The town seed from which each incident stream is derived.</param>
    internal Incidents(TownSimulation town, int seed)
    {
        this.town = town;
        fireRandom = new(SeededRandom.Derive(seed, 612_000));
        untilFire = fireRandom.Between(1, 23);
        accidentRandom = new(SeededRandom.Derive(seed, 613_000));
        untilAccident = accidentRandom.Between(1, 23);
        Fire = new(town, fireRandom, (scene, title, done) =>
            SceneEvent("fire", title, scene.Door, scene.Started, done));
    }

    /// <summary>
    /// Advances the active fire response even when random incidents are disabled.
    /// Separate countdowns in town hours schedule new fires and pedestrian accidents.
    /// </summary>
    /// <remarks>
    /// A due alarm retries every five simulation seconds until an eligible tenant is home.
    /// A due accident waits for a driver and pedestrian on conflicting paths.
    /// </remarks>
    internal void Update()
    {
        if (Collision != null && Collision.Person.Id >= town.Population) FinishImpact();
        Fire.Step();
        if (town.EventFrequency <= 0) { lateCar = null; return; }
        var step = FixedStep * TownHoursPerSecond * town.EventFrequency;
        if (town.Population > 0) untilFire = Math.Max(0, untilFire - step);
        // Sparse overnight traffic can defer a crossing. Carry at most one
        // interval into the morning, keeping a gap between actual impacts.
        if (town.Traffic > 0 && town.Population > 0) untilAccident = Math.Max(-24, untilAccident - step);
        if (untilFire <= 0 && Fire.Current == null && town.Elapsed >= retryFire)
        {
            if (Fire.TryStart()) untilFire = fireRandom.Between(14, 34);
            retryFire = town.Elapsed + 5;
        }
        if (lateCar != null && (town.Elapsed >= brakeAt || !lateWalker!.Crossing ||
            lateCar.Id >= town.Traffic || lateWalker.Id >= town.Population || !lateCar.Trip)) lateCar = null;
    }

    /// <summary>
    /// Clears active incidents, the bulletin, and any pending brake delay.
    /// The countdowns to the next random incidents retain their values.
    /// </summary>
    internal void Reset()
    {
        if (Collision != null) FinishImpact();
        Fire.Reset();
        localIncidents.Clear();
        lateCar = null;
        retryFire = 0;
    }

    internal static string SceneId(string kind, double start) => $"event-{kind}-{start:R}";

    /// <summary>
    /// Replaces the bulletin entry for this kind of incident. Reusing the original
    /// start time keeps the incident ID stable through resolution.
    /// </summary>
    /// <param name="kind">The incident category used as the bulletin key.</param>
    /// <param name="title">The current description or final outcome.</param>
    /// <param name="position">The scene location in town coordinates.</param>
    /// <param name="start">The original incident time in elapsed simulation seconds.</param>
    /// <param name="done"><see langword="true"/> to resolve the entry at the current simulation time.</param>
    private void SceneEvent(string kind, string title, Point position, double start, bool done = false)
    {
        localIncidents[kind] = new(SceneId(kind, start), kind, null, done, done ? title : "",
            start, done ? town.Elapsed : double.MaxValue, title, position.X, position.Z);
    }

    internal bool DelayedBrake(Car c, Resident n) => c == lateCar && n == lateWalker;

    /// <summary>
    /// Delays braking for at most one driver and pedestrian whose paths intersect.
    /// The final movement check still tests other obstacles and requires physical
    /// contact before recording an impact.
    /// </summary>
    /// <param name="c">The approaching vehicle whose braking may be delayed.</param>
    /// <param name="stop">The junction stop used to check signals, exit space and crossing pedestrians.</param>
    internal void CheckApproach(Car c, Stop stop)
    {
        if (untilAccident > 0 || town.EventFrequency <= 0 || Collision != null || lateCar != null) return;
        var localVan = c.Kind == "delivery" && c.Id < Visitors.FirstVisitor && c.Id != VehicleRecovery.Wrecker;
        if (!localVan && c.Kind is not ("sedan" or "taxi")) return;
        if (c.Id < Visitors.FirstVisitor && c.Occupants.Count == 0 || c.CurrentBay >= 0 ||
            !town.SignalAllows(stop) || town.Maneuvers.JunctionBlocked(c, stop) || !town.HasExitRoom(c, stop)) return;
        var forward = Point.FromYaw(c.Yaw);
        foreach (var n in town.Society.NearbyResidents(c.Position, 8))
        {
            if (!n.Crossing || n.Node / 4 != stop.Node || n.ReturningToCurb || n.Path.Count == 0 ||
                n.Id == Pepper.DogOwner || town.Schedule.HasDuty(n.Id) || town.Police.IsPoliceDuty(n.Id) || TownStaff.Roster.ContainsKey(n.Id) ||
                town.Brain.Residents[n.Id].Appearance!.Category == "child") continue;
            var delta = n.Position - c.Position;
            var gap = delta.Dot(forward) - (localVan ? 2.21 : 2.25);
            if (gap < 0 || gap > 4.5) continue;
            // Include cars that have slowed at the line. A mistaken restart
            // can reach the crosswalk even when the initial speed is zero.
            const double acceleration = 2.3;
            var seconds = Math.Max(gap / c.Cruise,
                (Math.Sqrt(c.Velocity * c.Velocity + 2 * acceleration * gap) - c.Velocity) / acceleration);
            if (seconds > 1.75) continue;
            var next = delta + (town.WalkPosition(n.Path[0]) - n.Position).Normalized * (seconds * n.WalkingPace);
            if (Math.Abs(next.Cross(forward)) > 1.08) continue;
            lateCar = c;
            lateWalker = n;
            brakeAt = town.Elapsed + seconds + .35;
            break;
        }
    }

    /// <summary>
    /// Stops the driver, assigns the pedestrian a recovery duty, and schedules
    /// the next accident from the time of impact.
    /// </summary>
    /// <param name="c">The striking vehicle, whose speed and direction are captured before it stops.</param>
    /// <param name="n">The pedestrian who receives the emergency recovery duty.</param>
    internal void StartImpact(Car c, Resident n)
    {
        var direction = Point.FromYaw(c.Yaw);
        Collision = new(n, c, n.Position, direction, c.Velocity, town.Elapsed);
        SceneEvent("accident", $"{n.Name} was struck in a crosswalk", n.Position, town.Elapsed);
        lateCar = null;
        untilAccident = Math.Max(3, untilAccident + accidentRandom.Between(18, 30));
        c.Velocity = 0;
        c.Status = "Stopped after a pedestrian accident";
        n.Yaw = c.Yaw + Math.PI;
        n.Walking = false;
        n.State = "Knocked down in the crosswalk";
        town.Brain.Assign(n.Id, new("accident", n.State, n.Position.X, n.Position.Z, false, false,
            false, null, null, null, "knockout", town.Elapsed + 34, []), Collision, DecisionType.EmergencyOverride,
            new("Pedestrian accident", "Recover after being struck in the crosswalk.", EventId: SceneId("accident", Collision.Start)));
    }

    private static double FlightTime(Impact hit) => .38 + hit.Speed * .055;

    /// <summary>
    /// Moves the pedestrian through a brief flight and a decelerating slide.
    /// The recovery duty continues until the pedestrian has stood up.
    /// </summary>
    /// <param name="hit">The collision that supplies the pedestrian, trajectory and start time.</param>
    internal void MoveImpact(Impact hit)
    {
        var n = hit.Person;
        var age = town.Elapsed - hit.Start;
        var flight = FlightTime(hit);
        var slide = Math.Clamp((age - flight) / .44, 0, 1);
        var distance = hit.Speed * .68 * (Math.Min(age, flight) + .22 * (2 * slide - slide * slide));
        var next = hit.From + hit.Direction * distance;
        // The walker must still be able to finish the crossing after recovery.
        // A sideways slide can leave a signal post between them and the curb.
        if ((!n.Crossing || n.Path.Count == 0 || town.SceneGeometry.WalkingPathClear(next, town.WalkPosition(n.Path[0]))) &&
            town.SceneGeometry.WalkingPathClear(n.Position, next) && !town.Society.VehicleBlocksStep(n.Position, next, hit.Driver))
            n.Position = next;
        n.Walking = false;
        n.State = age < flight ? "Knocked down in the crosswalk" : age < flight + Fight.KnockoutDuration ?
            "Dazed after a collision" : "Getting back up";
        if (age >= flight + Fight.KnockoutDuration + Fight.RecoveryDuration) FinishImpact(completed: true);
    }

    /// <summary>
    /// Selects the pedestrian's flight, knockout or recovery animation from time since impact.
    /// </summary>
    /// <param name="hit">The collision whose speed and start time determine the animation phase.</param>
    /// <returns>The pedestrian's pose with progress relative to the current phase.</returns>
    internal ActivityPose ImpactPose(Impact hit)
    {
        var t = town.Elapsed - hit.Start;
        var flight = FlightTime(hit);
        var n = hit.Person;
        var down = t - flight;
        return new($"accident/{n.Id}", t < flight ? "impact" : down < Fight.KnockoutDuration ? "knockout" : "recovering",
            n.Position.X, n.Position.Z, n.Yaw, t < flight ? t / flight : down < Fight.KnockoutDuration ?
            down / Fight.KnockoutDuration : Math.Clamp((down - Fight.KnockoutDuration) / Fight.RecoveryDuration, 0, 1));
    }

    /// <summary>
    /// Closes the incident and releases the recovery duty, preserving the pedestrian's
    /// path so they can finish crossing before choosing another destination.
    /// </summary>
    /// <param name="completed">True for a full recovery, false for an interrupted response.</param>
    private void FinishImpact(bool completed = false)
    {
        var hit = Collision!;
        var n = hit.Person;
        town.Brain.ReleaseDuty(n.Id, hit, completed ? DecisionOutcome.Completed : DecisionOutcome.Interrupted,
            completed ? "Recovered and stood up after the collision." : "The accident scene was reset.");
        SceneEvent("accident", $"{n.Name} is back on their feet", n.Position, hit.Start, true);
        Collision = null;
    }
}
