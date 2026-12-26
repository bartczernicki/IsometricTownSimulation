using System.Globalization;
using IsometricTownSimulation.Employment;
using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Intelligence.Memory;
using IsometricTownSimulation.Intelligence.Motivation;
using IsometricTownSimulation.Intelligence.Perception;
using IsometricTownSimulation.Intelligence.Planning;
using IsometricTownSimulation.Intelligence.Social;
using IsometricTownSimulation.Layouts;
using IsometricTownSimulation.Services.Police;
using ScheduledTrain = IsometricTownSimulation.Events.Scheduled.Train;

namespace IsometricTownSimulation.Intelligence;

/// <summary>
/// Coordinates resident cognition, from physical observations through goal selection and execution.
/// Owns the town's shared events, activity reservations and deterministic update order.
/// </summary>
public sealed partial class IntelligenceWorld
{
    /// <summary>Initial choice randomness shared by standalone worlds, hosted towns and the control panel.</summary>
    internal const double DefaultRandomness = .5;
    internal const double DefaultBaseRecall = .8;
    internal const double DefaultTravelVariation = .2;

    private readonly int seed;
    private readonly DistributionProfile profile;
    private readonly bool expanded;
    private readonly int vehicleCapacity;
    private readonly SeededRandom random;
    private readonly List<ResidentIdentity> residents = [];
    private readonly List<SemanticAffordance> affordances = [];
    private readonly List<TownEvent> events = [];
    private readonly Dictionary<string, TownEvent> eventsById = new(StringComparer.Ordinal);
    private (int Active, double? RainUntil)? eventSummary;
    private readonly List<SemanticAffordance> publicAffordances = [];
    private readonly Dictionary<string, SemanticAffordance> byAffordance = [];
    private readonly ObservationIndex<AgentSample> observations;
    private readonly int[] localCrowds;
    private readonly ObservationIndex<VehicleSample> vehicleObservations;
    private readonly Dictionary<int, double> stopped = [];
    private readonly SpatialHash spatial = new();
    private readonly ActivitySelection activitySelection = new();
    private readonly List<int> decayIds = [];
    private readonly KnowledgeSharing knowledge;
    private readonly Mind[] minds;
    private double now;
    private double hour = 15.5;
    private double randomness = DefaultRandomness;
    private double baseRecall = DefaultBaseRecall;
    private double travelVariation = DefaultTravelVariation;
    private double sociability = 1;
    private double eventFrequency = 1;
    private string weather = "clear";
    private int population;
    private int eventSequence;
    private long decisionSequence;
    private long cognitiveUpdates;
    private long plannerExpansions;
    private long perceptionCandidates;
    private int conversationCount;
    private double previousHour = -1;
    private double trainUntil;
    private (double X, double Z)? focus;
    private readonly Dictionary<string, double> cascadeCooldown = [];

    public IReadOnlyList<ResidentIdentity> Residents { get; }
    public IReadOnlyList<SemanticAffordance> Affordances { get; }
    public IReadOnlyList<TownEvent> Events { get; }
    public double Elapsed => now;
    internal double Hour => hour;
    public string? WeatherOverride => EventSummary.RainUntil.HasValue ? "rain" : null;
    public TrainSchedule Train => new(15.25, AtPlatform, trainUntil, ScheduledTrain.NextArrival(now));

    /// <summary>Sets the camera position used to space out decisions for distant residents.</summary>
    /// <param name="x">Finite world X coordinate of the camera focus.</param>
    /// <param name="z">Finite world Z coordinate of the camera focus.</param>
    /// <exception cref="ArgumentOutOfRangeException">Either coordinate is nonfinite.</exception>
    public void SetFocus(double x, double z)
    {
        if (!double.IsFinite(x) || !double.IsFinite(z)) throw new ArgumentOutOfRangeException(nameof(x));
        focus = (x, z);
    }
    public IntelligenceMetrics Metrics => new(observations.Values.Count(o => o.Active), residents.Count(r => r.VehicleId is not null),
        cognitiveUpdates, plannerExpansions, perceptionCandidates, conversationCount,
        affordances.Sum(a => a.Slots.Count), minds.Sum(m => m.Memory.Count), minds.Sum(m => m.Relationships.Count),
        minds.Sum(m => m.Memory.Information.Count), EventSummary.Active);

    /// <summary>Creates the town's destinations, residents and daily routines.</summary>
    /// <param name="seed">Seed for the town and each resident's independent random stream.</param>
    /// <param name="capacity">Number of resident identities to create, from 1 to 2,000.</param>
    /// <param name="vehicleCapacity">Number of vehicle IDs to track, from 0 to 2,000, capped at the resident count.</param>
    /// <param name="expanded">Whether to include neighborhood venues, town staff and the extended activity rules.</param>
    /// <param name="profile">Initial trait and need distributions, uniform by default.</param>
    /// <exception cref="ArgumentOutOfRangeException">A capacity or distribution is invalid.</exception>
    public IntelligenceWorld(int seed = 1946, int capacity = TownSetupOptions.MaxPeople,
        int vehicleCapacity = TownSetupOptions.MaxTraffic, bool expanded = false, DistributionProfile profile = default)
    {
        profile.Validate();
        if (capacity is < 1 or > 2000) throw new ArgumentOutOfRangeException(nameof(capacity));
        if (vehicleCapacity < 0 || vehicleCapacity > 2000) throw new ArgumentOutOfRangeException(nameof(vehicleCapacity));
        vehicleCapacity = Math.Min(vehicleCapacity, capacity);
        // Snapshot generation reads Residents once per person. Create each wrapper
        // once for the whole world. Changes to the underlying lists remain visible
        // through these views, including new events and imported destinations.
        Residents = residents.AsReadOnly();
        Affordances = affordances.AsReadOnly();
        Events = events.AsReadOnly();
        this.seed = seed;
        this.profile = profile;
        this.expanded = expanded;
        this.vehicleCapacity = vehicleCapacity;
        knowledge = new(eventsById);
        observations = new(capacity);
        localCrowds = new int[capacity];
        vehicleObservations = new(vehicleCapacity);
        random = new(unchecked((ulong)(long)seed));
        CreatePlaces();
        if (expanded) CreateNeighborhood();
        postedHours.AddRange(publicAffordances.Where(a =>
            a.Indoor && !a.Id.StartsWith("home-", StringComparison.Ordinal) || a.Id is "cafe" or "hall" or "newsstand"));
        if (expanded) AddNightVenues();
        minds = new Mind[capacity];
        string[] names = ["Arthur", "Eleanor", "Walter", "Dorothy", "Henry", "Margaret", "George", "Ruth", "Edward", "Betty", "Frank", "Alice", "James", "Helen", "William", "Clara", "Robert", "Mary", "Thomas", "Florence", "Charles", "Virginia", "Joseph", "Frances"];
        string[] surnames = ["Miller", "Bennett", "Harris", "Wilson", "Cooper", "Anderson", "Whitman", "Ellis", "Parker", "Sullivan",
            "Davis", "Cole", "Martinez", "Murray", "Barrett", "Green", "Carver", "Butler", "Ryan", "Perry", "Hall", "Taylor",
            "Booker", "Hughes", "Clark", "Young", "Carter", "Walker", "Brooks", "Henderson", "Costa", "Foster", "Kim",
            "Lopez", "Wallace", "Harper", "Zimmer", "Murphy", "Rivera", "Garcia", "West", "Morris", "Watson"];
        string[] roles = ["newsboy", "sweeper", "mechanic", "officer", "gardener", "seated", "seated", "hopscotch", "chase", "chase", "dogowner", "postal"];
        string[] occupations = ["Newspaper seller", "Street cleaner", "Mechanic", "Police officer", "Gardener", "Retired teacher", "Retired carpenter", "Student", "Student", "Student", "Accountant", "Postal carrier"];
        (double X, double Z)[] legacyWork = [(-12, 26.8), (-25.5, 10.5), (38, 35), (-14.6, 15), (10.5, 10.5), (-12, 38.5), (-11, 39.6), (25.1, 4), (9, 7), (11, 7), (-14.7, -14.7), (14.8, -27)];
        var ownerStart = capacity >= 160 ? 80 : Math.Max(0, capacity - vehicleCapacity);
        var ownerCount = Math.Min(vehicleCapacity, capacity - ownerStart);
        // Keep the former hall's workplace slot so unrelated seeded jobs stay stable.
        var workplaces = publicAffordances.Where(a => (a.Indoor || a.Id == "hall") && !a.Id.StartsWith("home-", StringComparison.Ordinal))
            .Select(a => a.Id switch
            {
                "hall" => byAffordance["school"],
                // Keep the old store's position in the seeded job list. Only the
                // three rostered officers work at the police station.
                "police" => byAffordance[expanded ? "market" : "hardware"],
                _ => a
            }).ToArray();
        Span<double> preferences = stackalloc double[ResidentGeneration.Activities.Length];
        for (var id = 0; id < capacity; id++)
        {
            var (p, needs, rng) = ResidentGeneration.Generate(seed, id, profile, preferences);
            var (building, unit) = AddressOf(id);
            var homeStand = byAffordance["home-" + building];
            var label = expanded && building < 3 ? "room" : "apartment";
            var home = new SemanticAddress("apartment-" + id, $"{homeStand.Name}, {label} {unit + 1}", homeStand.X, homeStand.Z);
            var role = id < 12 ? roles[id] : expanded && id is 12 or 14 ? "officer" : id % 15 == 0 ? "postal" : "walker";
            int? vehicleId = id >= ownerStart && id < ownerStart + ownerCount ? id - ownerStart : null;
            var appearance = ComposeAppearance(seed, id, role, vehicleId.HasValue);
            var student = expanded && appearance.Category == "child" && id > 12;
            var workplace = student ? byAffordance["school"] : role == "postal" ? byAffordance["post"] : workplaces[id % workplaces.Length];
            var staff = expanded ? TownStaff.Roster.GetValueOrDefault(id) : null;
            if (staff != null) workplace = byAffordance[staff.Site];
            if (expanded && role == "mechanic") workplace = byAffordance["gas"];
            if (expanded && role == "officer") workplace = byAffordance["police"];
            var work = role == "postal" || expanded && role is "mechanic" or "officer"
                ? new SemanticAddress(workplace.PlaceId, workplace.Name, workplace.X, workplace.Z)
                : id < 12
                ? new SemanticAddress("work-" + id, occupations[id] + " rounds", legacyWork[id].X, legacyWork[id].Z)
                : new SemanticAddress(workplace.PlaceId, workplace.Name, workplace.X, workplace.Z);
            var identity = new ResidentIdentity(id, $"{names[id % names.Length]} {surnames[id / 7 % surnames.Length]}",
                id < 12 ? occupations[id] : student ? "Student" : role == "postal" ? "Postal carrier" :
                    role == "officer" ? "Police officer" : staff != null ? $"{workplace.Name} owner" : $"{workplace.Name} employee", home, work, p, vehicleId, role,
                expanded ? homeStand.Id : homeStand.PlaceId, unit, appearance);
            residents.Add(identity);
            var mind = minds[id] = new(identity, rng)
            {
                Needs = needs,
                // The staff at Harris Hardware and Miller's carry their own work kits.
                HasTools = expanded && (work.Id == byAffordance["hardware"].PlaceId || work.Id == byAffordance["gas"].PlaceId),
                NextThink = id % 20 * .07
            };
            for (var i = 0; i < preferences.Length; i++)
                mind.Preferences[ResidentGeneration.Activities[i]] = preferences[i];
            var shift = BuildRoutine(mind, workplace);
            var bed = Add($"bed-{id}", home.Name, homeStand.PlaceId, "rest", home.X, home.Z, 1,
                expanded ? 60 + p.Habit * 100 : 35, 0, 24, true, id, "Own apartment", "sleep in own apartment");
            var job = Add($"shift-{id}", role == "postal" ? work.Name + " · sorting letters" : work.Name, work.Id, "work",
                work.X, work.Z, 1, 18, shift.StartHour, shift.EndHour, id >= 12 || role == "postal", id,
                "Own workplace; personal shift opening hours", "purpose");
            mind.Memory.Discovered.UnionWith([bed.Id, job.Id, "police", "hardware", "fountain", "clock", "bench-0", "diner", "cafe"]);
            if (expanded)
            {
                mind.Memory.Discovered.Add($"bench-{id % 6}");
                if (appearance.Category == "child") mind.Memory.Discovered.UnionWith(["play", "hall", "school", "catch", "hopscotch"]);
                if (id % 4 == 1) mind.Memory.Discovered.Add("station-wait");
                if (id % 3 == 2) mind.Memory.Discovered.UnionWith(["market", "library"]);
            }
            mind.Intent = Idle(mind, null);
        }
    }

    /// <summary>Adjusts how residents choose activities, approach neighbors or encounter events.</summary>
    /// <param name="key">Behavior setting to adjust.</param>
    /// <param name="value">Finite setting value, clamped to the selected control’s range.</param>
    /// <exception cref="ArgumentException">The setting name is unknown.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The value is nonfinite.</exception>
    public void Configure(string key, double value)
    {
        if (!double.IsFinite(value)) throw new ArgumentOutOfRangeException(nameof(value));
        switch (key)
        {
            case "baseRecall": baseRecall = Math.Clamp(value, 0, 1); break;
            case "travelVariation": travelVariation = Math.Clamp(value, 0, .5); break;
            case "randomness": randomness = Math.Clamp(value, 0, 3); break;
            case "sociability": sociability = Math.Clamp(value, 0, 3); break;
            case "eventFrequency": eventFrequency = Math.Clamp(value, 0, 3); break;
            default: throw new ArgumentException("Supported settings: randomness, baseRecall, travelVariation, sociability, eventFrequency.", nameof(key));
        }
    }

    /// <summary>Observes the world, updates needs and chooses intentions in resident order.</summary>
    /// <param name="dt">Simulation seconds to advance, from 0 to 60.</param>
    /// <param name="elapsed">Nondecreasing elapsed simulation time in seconds.</param>
    /// <param name="hour">Town clock in fractional hours, wrapped into a 24-hour day.</param>
    /// <param name="weather">Host weather before any active rain event is applied.</param>
    /// <param name="population">Number of resident IDs eligible to be active, starting at zero.</param>
    /// <param name="agents">Resident observations for this tick. Missing residents are treated as inactive.</param>
    /// <param name="vehicles">Vehicle observations for this tick, including parking and fault states.</param>
    /// <param name="crowdCounts">Neighbor counts from 0 to 9 for every resident ID, or <see langword="null"/> to compute them locally.</param>
    /// <exception cref="ArgumentNullException">Either observation collection is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A time is nonfinite, elapsed time goes backward or the step is outside its range.</exception>
    /// <exception cref="ArgumentException">The crowd counts have the wrong length or contain an invalid count.</exception>
    public void Step(double dt, double elapsed, double hour, string weather, int population,
        IReadOnlyList<AgentObservation> agents, IReadOnlyList<VehicleObservation> vehicles, IReadOnlyList<int>? crowdCounts = null)
    {
        ArgumentNullException.ThrowIfNull(agents);
        ArgumentNullException.ThrowIfNull(vehicles);
        var previousElapsed = BeginStep(dt, elapsed, hour, weather, population, crowdCounts);
        observations.Clear();
        vehicleObservations.Clear();
        foreach (var agent in agents) Observe(AgentSample.From(agent));
        foreach (var vehicle in vehicles) Observe(VehicleSample.From(vehicle));
        UpdateMinds(dt, previousElapsed, crowdCounts);
    }

    /// <summary>
    /// Applies the validation and decision order of <see cref="Step"/> directly to the town's
    /// value samples, avoiding allocation of public observation objects on every tick.
    /// </summary>
    /// <param name="dt">Simulation seconds to advance, from 0 to 60.</param>
    /// <param name="elapsed">Nondecreasing elapsed simulation time in seconds.</param>
    /// <param name="hour">Town clock in fractional hours, wrapped into a 24-hour day.</param>
    /// <param name="weather">Host weather before any active rain event is applied.</param>
    /// <param name="population">Number of resident IDs eligible to be active, starting at zero.</param>
    /// <param name="agents">Resident observations for this tick. Missing residents are treated as inactive.</param>
    /// <param name="vehicles">Vehicle observations for this tick, including parking and fault states.</param>
    /// <param name="crowdCounts">Neighbor counts from 0 to 9 for every resident ID, or <see langword="null"/> to compute them locally.</param>
    internal void StepSamples(double dt, double elapsed, double hour, string weather, int population,
        AgentSample[] agents, VehicleSample[] vehicles, IReadOnlyList<int>? crowdCounts)
    {
        var previousElapsed = BeginStep(dt, elapsed, hour, weather, population, crowdCounts);
        // The town writes a full frame in ID order. Keep the sparse, validating
        // path for any partial, reordered or malformed observations.
        if (CompleteFrame(agents)) observations.ReplaceOrdered(agents);
        else
        {
            observations.Clear();
            foreach (var agent in agents) Observe(agent);
        }
        if (CompleteFrame(vehicles)) vehicleObservations.ReplaceOrdered(vehicles);
        else
        {
            vehicleObservations.Clear();
            foreach (var vehicle in vehicles) Observe(vehicle);
        }
        UpdateMinds(dt, previousElapsed, crowdCounts);
    }

    private bool CompleteFrame(ReadOnlySpan<AgentSample> agents)
    {
        if (agents.Length != minds.Length) return false;
        for (int id = 0; id < agents.Length; ++id)
        {
            ref readonly var a = ref agents[id];
            if (a.Id != id || !double.IsFinite(a.X) || !double.IsFinite(a.Z) || a.Active && id >= population) return false;
        }
        return true;
    }

    private bool CompleteFrame(ReadOnlySpan<VehicleSample> vehicles)
    {
        if (vehicles.Length != vehicleCapacity) return false;
        for (int id = 0; id < vehicles.Length; ++id)
        {
            ref readonly var v = ref vehicles[id];
            if (v.Id != id || !double.IsFinite(v.X) || !double.IsFinite(v.Z) ||
                !double.IsFinite(v.Speed) || !double.IsFinite(v.Yaw)) return false;
        }
        return true;
    }

    /// <summary>
    /// Validates the tick, sets the clock and population limit, and clears the previous observation indexes.
    /// </summary>
    /// <param name="dt">Simulation seconds to advance, from 0 to 60.</param>
    /// <param name="elapsed">Nondecreasing simulation time in seconds.</param>
    /// <param name="hour">Town time in hours, wrapped into a 24-hour day.</param>
    /// <param name="weather">Host weather before any active rain event is applied.</param>
    /// <param name="population">Number of resident IDs eligible to be active, starting at zero.</param>
    /// <param name="crowdCounts">Optional count per resident ID, including inactive IDs. Each count must be from 0 to 9.</param>
    /// <returns>The previous elapsed time in seconds for detecting changes across the tick.</returns>
    private double BeginStep(double dt, double elapsed, double hour, string weather, int population, IReadOnlyList<int>? crowdCounts)
    {
        if (!double.IsFinite(dt) || dt < 0 || dt > 60 || !double.IsFinite(elapsed) || elapsed < now ||
            !double.IsFinite(hour)) throw new ArgumentOutOfRangeException(nameof(dt), "Finite dt in [0,60], monotonic elapsed, and finite hour required.");
        if (crowdCounts is not null && (crowdCounts.Count != minds.Length || crowdCounts.Any(c => c is < 0 or > 9)))
            throw new ArgumentException("Crowding counts must cover all residents and range from zero to nine.", nameof(crowdCounts));
        var previousElapsed = now;
        now = elapsed;
        this.hour = (hour % 24 + 24) % 24;
        this.weather = weather ?? "clear";
        this.population = Math.Clamp(population, 0, minds.Length);
        return previousElapsed;
    }

    /// <summary>
    /// Records a valid physical sample and marks residents beyond the population limit inactive.
    /// </summary>
    /// <param name="a">Resident observation with a world position and zero-based ID.</param>
    private void Observe(AgentSample a)
    {
        if (a.Id < 0 || a.Id >= minds.Length || !double.IsFinite(a.X) || !double.IsFinite(a.Z)) return;
        observations.Set(a.Id, a.Active && a.Id >= population ? a with { Active = false } : a);
    }

    /// <summary>
    /// Indexes a vehicle observation only when its ID is in range and its position, speed and heading are
    /// finite.
    /// </summary>
    /// <param name="v">Vehicle state supplied by the host for this tick.</param>
    private void Observe(VehicleSample v)
    {
        if (v.Id >= 0 && v.Id < vehicleCapacity && double.IsFinite(v.X) && double.IsFinite(v.Z) &&
            double.IsFinite(v.Speed) && double.IsFinite(v.Yaw))
            vehicleObservations.Set(v.Id, v);
    }

    // A missing resident id means the host supplied no position. A default
    // value sample would incorrectly put that resident at the town origin.
    private AgentSample? ObservationOf(int id) => observations.TryGetValue(id, out var sample) ? sample : null;

    /// <summary>
    /// Updates needs even for inactive residents. Active residents follow their
    /// current plans each step, while perception and planning can run less often
    /// for residents farther from the camera.
    /// </summary>
    /// <param name="dt">Simulation seconds since the previous tick.</param>
    /// <param name="previousElapsed">Elapsed simulation seconds before this tick, used to detect train arrivals.</param>
    /// <param name="crowdCounts">Neighbor counts indexed by resident ID, or <see langword="null"/> to compute them locally.</param>
    private void UpdateMinds(double dt, double previousElapsed, IReadOnlyList<int>? crowdCounts)
    {
        spatial.Rebuild(observations.Samples);
        if (crowdCounts is null) spatial.FillCrowds(localCrowds, observations.Samples);
        UpdateEvents(dt, previousElapsed);
        UpdateAvailability();
        var raining = EffectiveRain;
        var emotionBlend = EmotionDynamics.Blend(dt);
        foreach (var mind in minds)
        {
            // Needs age even off-screen or outside the population limit. Read
            // the previous intent before releasing any work from the last step.
            var id = mind.Identity.Id;
            var present = observations.TryGetValue(id, out var observation);
            UpdateNeeds(mind, in observation, dt, crowdCounts is null ? localCrowds[id] : crowdCounts[id], raining, emotionBlend);
            if (!present || !observation.Active)
            {
                SetInactive(mind, present ? observation : null);
                continue;
            }
            var inspecting = Inspecting?.Invoke(id) == true;
            if (inspecting || mind.OnDuty)
            {
                // Everyone hears town news, but an inspection keeps the controller
                // in charge even if the resident's usual duty allows a response.
                if (now < mind.NextThink) continue;
                mind.NextThink = now + 1;
                Perceive(mind, observation);
                Decay(mind);
                if (!inspecting && !observation.Inside && id != TownStaff.Publican &&
                    mind.Intent.Activity is not ("nightwalk" or "pupil" or "recess" or "band" or "police" or "custody" or "daypost" or "shopkeeper"))
                    TryEmergency(mind, observation);
                continue;
            }
            var mechanicOnShift = expanded && mind.Identity.Role == "mechanic" && byAffordance["shift-2"].Available;
            if (mechanicOnShift && mind.Goal?.Id != "shift-2")
            {
                Interrupt(mind, "Opening the service station.", false);
                var shift = byAffordance["shift-2"];
                StartGoal(mind, shift, "Tending the pumps during the service station’s opening hours.",
                    DecisionType.ScheduledObligation, new("Service station shift", "The mechanic is scheduled to tend the pumps.",
                        shift.Opens, shift.Closes));
            }
            else Execute(mind, observation);
            if (now < mind.NextThink) continue;
            cognitiveUpdates++;
            ObserveProgress(mind, observation);
            var cameraDistance = focus is { } camera ? Distance(camera.X, camera.Z, observation.X, observation.Z) : 0;
            var minimumInterval = cameraDistance > 65 ? 5 : cameraDistance > 35 ? 2.5 : 0;
            var interval = observation.Inside ? 3.5 : observation.VehicleId is not null ? 2.5 : .8 + id % 7 * .1;
            mind.NextThink = now + Math.Max(minimumInterval, interval);
            Perceive(mind, observation);
            Decay(mind);
            if (!mechanicOnShift) Decide(mind, observation);
        }
        if (expanded) UpdatePlayRounds();
        foreach (var a in affordances)
        {
            var occupancy = 0;
            foreach (var slot in a.Slots)
            {
                var mind = minds[slot.ResidentId];
                if (mind.Stage is "Perform" or "Acquire" && mind.Intent.AffordanceId == a.Id) occupancy++;
            }
            a.Occupancy = occupancy;
        }
    }

    /// <summary>
    /// Ends any remaining plans and holds the resident idle while the physical actor is absent or inactive.
    /// </summary>
    /// <param name="mind">Resident whose current commitments must be released.</param>
    /// <param name="observation">Last supplied position and vehicle, or <see langword="null"/> to use the home position.</param>
    private void SetInactive(Mind mind, AgentSample? observation)
    {
        const string reason = "Inactive physical actor; reservations released.";
        // UpdateAvailability already removed inactive residents' reservations.
        // Interrupt once on deactivation to end plans and shared activities.
        // Repeat only if new work arrived between ticks, even at zero population.
        if (mind.InactiveAt is null || mind.Goal is not null || mind.Partner is not null ||
            mind.Playmate is not null || mind.Slot is not null || mind.SlotGesture is not null ||
            mind.Lunch || mind.Plan.Count != 0 || mind.PlanIndex != 0 || mind.Stage != "Idle")
            Interrupt(mind, reason, false);
        else
        {
            mind.CommitmentUntil = now;
            mind.Reason = reason;
        }

        // Most inactive ticks change only the time. Reuse the immutable intent
        // until its destination, vehicle or plan changes. IntentUntil supplies
        // the latest timestamp when a caller asks for that resident's intent.
        var idle = mind.Intent;
        if (mind.InactiveAt is null || idle.DestinationX != (observation?.X ?? mind.Identity.Home.X) ||
            idle.DestinationZ != (observation?.Z ?? mind.Identity.Home.Z) ||
            idle.VehicleId != observation?.VehicleId || !ReferenceEquals(idle.Plan, mind.PlanView))
            mind.Intent = Idle(mind, observation);
        mind.InactiveAt = now;
    }

    /// <summary>Reads the resident's current instructions for the physical simulation.</summary>
    /// <param name="id">Zero-based resident ID.</param>
    /// <returns>The intent with the current commitment deadline and carried item.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="id"/> is outside the resident registry.</exception>
    public AgentIntent GetIntent(int id)
    {
        var mind = GetMind(id);
        return mind.Intent with { CommitmentUntil = mind.IntentUntil, CarriedItem = Carrying(mind) };
    }

    /// <summary>
    /// Reads the movement intent with its current commitment deadline, reusing the existing record
    /// when the deadline has not changed.
    /// </summary>
    /// <param name="id">Resident ID whose intent is needed for this step.</param>
    /// <returns>The intent used by physical controllers, without refreshing the carried item.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The ID is outside the resident registry.</exception>
    internal AgentIntent GetCurrentIntent(int id)
    {
        var mind = GetMind(id);
        return mind.IntentUntil == mind.Intent.CommitmentUntil
            ? mind.Intent : mind.Intent with { CommitmentUntil = mind.IntentUntil };
    }
    internal string GetCarriedItem(int id) => Carrying(GetMind(id));

    /// <summary>Exposes a resident's daily routine for scheduling and inspection.</summary>
    /// <param name="id">Zero-based ID of the resident.</param>
    /// <returns>A read-only view of the scheduled activities and their importance.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="id"/> is outside the resident registry.</exception>
    public IReadOnlyList<ScheduleEntry> GetSchedule(int id) => GetMind(id).Schedule.AsReadOnly();

    /// <summary>Checks the resident's latest observation for visibility to nearby pedestrians.</summary>
    /// <param name="id">Zero-based resident ID.</param>
    /// <returns>Eight world units for an active pedestrian outdoors, otherwise zero.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="id"/> is outside the resident registry.</exception>
    public double GetPerceptionRange(int id)
    {
        GetMind(id);
        return observations.TryGetValue(id, out var o) && o.Active && !o.Inside && o.VehicleId is null ? 8 : 0;
    }

    /// <summary>
    /// Scores known destinations from the observed position, falling back to home when the resident is
    /// absent. Assumes full recall and typical travel times. No choice is sampled.
    /// </summary>
    /// <param name="residentId">ID of the resident whose needs, memories and schedule affect the scores.</param>
    /// <returns>Eligible choices and their probabilities in discovery order.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="residentId"/> is outside the resident registry.</exception>
    public IReadOnlyList<ChoiceEstimate> EvaluateChoices(int residentId)
    {
        var m = GetMind(residentId);
        var o = ObservationOf(residentId) ?? new(residentId, m.Identity.Home.X, m.Identity.Home.Z, true, false, false, null, "unknown");
        return Evaluate(m, o, out _).AsReadOnly();
    }

    /// <summary>
    /// Returns the resident's retained softmax draws, newest first. Reading history never
    /// evaluates current choices. Legacy episodes with no recorded draw remain in the inspector.
    /// </summary>
    /// <param name="residentId">ID of the resident whose decision evidence to read.</param>
    /// <returns>Recorded selections and their original probabilities, draws and outcomes.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="residentId"/> is outside the resident registry.</exception>
    public IReadOnlyList<DecisionTrace> GetDecisionTraces(int residentId) =>
        GetMind(residentId).Memory.SampledDecisions()
            .Select(e => Trace(residentId, e)).ToList().AsReadOnly();

    /// <summary>Resolves current display names while preserving the evidence from a recorded choice.</summary>
    /// <param name="residentId">ID of the resident who made the choice.</param>
    /// <param name="entry">Retained episode containing a sampled decision and its evidence.</param>
    /// <returns>A trace of the original candidates, winning interval and outcome.</returns>
    private DecisionTrace Trace(int residentId, MemoryEntry entry)
    {
        var decision = entry.Decision!;
        var data = decision.Evidence!;
        // Only names are looked up today. The distance, scores and draw are historical.
        var candidates = decision.Candidates.Select(c => c with
        {
            DisplayName = byAffordance.GetValueOrDefault(c.AffordanceId)?.Name ?? c.AffordanceId
        }).ToArray();
        return new(data.DecisionId, residentId, entry.At, data.DecisionSource, Array.AsReadOnly(candidates),
            data.CandidateCount, data.Temperature, data.RandomDraw, data.IntervalStart, data.IntervalEnd,
            decision.SelectedAffordanceId, data.OtherProbability, data.Outcome, data.OutcomeTime, data.OutcomeReason)
            { DrawRank = data.DrawRank };
    }

    /// <summary>
    /// Builds an inspector row for a sampled decision, falling back to the saved candidate list
    /// when an older memory lacks draw evidence.
    /// </summary>
    /// <param name="residentId">Resident whose decision trace can be reconstructed.</param>
    /// <param name="entry">Memory entry containing the sampled choice.</param>
    /// <param name="history">Captured decisions to check for an existing trace.</param>
    /// <returns>A row containing the selected probability and a trace when evidence is available.</returns>
    private InspectorRow DecisionRow(int residentId, MemoryEntry entry, IReadOnlyList<DecisionRecord> history)
    {
        var decision = entry.Decision!;
        if (decision.Evidence is null)
            return new($"{entry.At:F1} · {decision.SelectedAffordanceId}",
                $"u={decision.Utility:F3}; p={decision.Probability:0.00%}; {decision.Reason}; candidates: " +
                string.Join("; ", decision.Candidates.Select(c => $"{c.AffordanceId} u={c.Utility:F3} p={c.Probability:0.00%} {c.Reason}")),
                decision.Probability);
        var trace = history.FirstOrDefault(d => d.DecisionId == decision.Evidence.DecisionId)?.ProbabilisticTrace
            ?? Trace(residentId, entry);
        return new($"{entry.At:F1} · {trace.SelectedCandidate.DisplayName}",
            $"{trace.Outcome} · {decision.Probability:0.00%} · draw {trace.RandomDraw:0.00%}", decision.Probability) { Trace = trace };
    }

    /// <summary>Requests an errand subject to destination eligibility and normal travel requirements.</summary>
    /// <param name="residentId">ID of the resident receiving the request.</param>
    /// <param name="affordanceId">Destination key in the town's activity catalog.</param>
    /// <param name="urgent">Whether to interrupt a conversation or protected goal. Physical duties still take priority.</param>
    /// <returns>True if the resident started a plan for the destination.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="residentId"/> is outside the resident registry.</exception>
    public bool RequestActivity(int residentId, string affordanceId, bool urgent = false) =>
        RequestActivity(residentId, affordanceId, urgent, DecisionType.AssignedActivity,
            new("Requested errand", urgent ? "An urgent request took priority." : "The resident accepted a requested errand.",
                Eligibility: "The destination was available and the resident was eligible."));

    /// <summary>
    /// Checks eligibility and commitment rules before recording a requested activity and planning its
    /// journey.
    /// </summary>
    /// <param name="residentId">ID of the prospective participant.</param>
    /// <param name="affordanceId">Key of the requested destination.</param>
    /// <param name="urgent">Whether to bypass the normal checks for yielding a commitment.</param>
    /// <param name="type">Source of the request, used to recognize scheduled obligations.</param>
    /// <param name="trigger">Evidence explaining why the assignment was offered.</param>
    /// <returns>True if the resident accepted the request and a plan was started.</returns>
    internal bool RequestActivity(int residentId, string affordanceId, bool urgent, DecisionType type, DecisionTrigger trigger)
    {
        var m = GetMind(residentId);
        // A physical controller must release its duty first. While on duty the
        // resident cannot execute an errand, and the town omits it from saves.
        if (m.OnDuty) return false;
        if (!byAffordance.TryGetValue(affordanceId, out var a) || !Eligible(m, a)) return false;
        if (!urgent && (m.Partner is not null || !CanYield(m, type == DecisionType.ScheduledObligation))) return false;
        Interrupt(m, urgent ? "Urgent host request interrupted the prior commitment." : "Accepted a requested errand.", false);
        m.Memory.Discovered.Add(a.Id);
        return StartGoal(m, a, "Accepted requested errand; physical prerequisites still apply.", type, trigger);
    }

    /// <summary>Stops the activity, releases any paired playmate and schedules a new decision.</summary>
    /// <param name="residentId">ID of the resident whose activity the host stopped.</param>
    /// <param name="reason">Nonblank explanation recorded with the interruption.</param>
    /// <exception cref="ArgumentException">The reason is null, empty or whitespace.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="residentId"/> is outside the resident registry.</exception>
    public void NotifyInterrupted(int residentId, string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        var m = GetMind(residentId);
        // A host interruption can happen between steps. Release both players
        // before a new child is allowed to reserve either of the two spots.
        if (m.Playmate is int peer && minds[peer].Playmate == residentId)
            Stop(minds[peer], "Playmate left the lawn.");
        Stop(m, reason);

        void Stop(Mind player, string why)
        {
            Interrupt(player, why, true);
            player.NextThink = now + 1;
            player.Intent = Idle(player, ObservationOf(player.Identity.Id));
        }
    }

    /// <summary>Offers a greeting and commits both residents to a conversation if they agree.</summary>
    /// <param name="initiatorId">ID of the resident considering a greeting.</param>
    /// <param name="recipientId">ID of the neighbor who may respond.</param>
    /// <returns>True if a reciprocal greeting began.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Either participant ID is outside the resident registry.</exception>
    public bool OfferConversation(int initiatorId, int recipientId) =>
        Invite(initiatorId, recipientId) == InvitationOutcome.Accepted;

    /// <summary>
    /// Checks both residents' availability, samples their willingness and records matching commitments when
    /// both accept.
    /// </summary>
    /// <param name="initiatorId">ID of the resident who may offer a greeting.</param>
    /// <param name="recipientId">ID of the neighbor whose response is sampled only after an invitation.</param>
    /// <returns>The outcome, distinguishing ineligibility, hesitation, refusal and acceptance.</returns>
    private InvitationOutcome Invite(int initiatorId, int recipientId)
    {
        var a = GetMind(initiatorId);
        var b = GetMind(recipientId);
        if (now < a.NextInvitationAt || AwaitingDispute(initiatorId) || AwaitingDispute(recipientId) ||
            Inspecting?.Invoke(initiatorId) == true || Inspecting?.Invoke(recipientId) == true ||
            a.OnDuty || b.OnDuty || initiatorId == recipientId ||
            !CanYield(a) || !CanYield(b) ||
            !observations.TryGetValue(initiatorId, out var oa) || !observations.TryGetValue(recipientId, out var ob) ||
            !ConversationPolicy.CanMeet(in oa, in ob) ||
            !ConversationPolicy.IsAvailable(a.Partner, a.Goal is not null, a.CommitmentUntil, a.Cooldowns.GetValueOrDefault(recipientId), now) ||
            !ConversationPolicy.IsAvailable(b.Partner, b.Goal is not null, b.CommitmentUntil, b.Cooldowns.GetValueOrDefault(initiatorId), now))
            return InvitationOutcome.Ineligible;
        var ap = ConversationPolicy.Acceptance(a.Identity.Personality, in a.Needs, in a.Emotion,
            a.Relationships.GetValueOrDefault(recipientId), sociability);
        var bp = ConversationPolicy.Acceptance(b.Identity.Personality, in b.Needs, in b.Emotion,
            b.Relationships.GetValueOrDefault(initiatorId), sociability);
        var outcome = ConversationPolicy.Sample(a.Random, ap, b.Random, bp, out var invitation, out var response);
        if (outcome == InvitationOutcome.Hesitated)
        {
            a.NextInvitationAt = now + ConversationPolicy.RetryDelay;
            a.Memory.Remember(now, "hesitation", "Thought about saying hello but held back.", null, null, .2);
            return outcome;
        }
        if (outcome == InvitationOutcome.Declined)
        {
            a.Cooldowns[recipientId] = b.Cooldowns[initiatorId] = now + ConversationPolicy.RetryDelay;
            a.Memory.Remember(now, "social", $"Invitation to {b.Identity.Name} was declined.", recipientId, null, .2);
            if (expanded) ConsiderGrievance(a, b);
            return outcome;
        }
        Interrupt(a, "Mutually accepted conversation.", false);
        Interrupt(b, "Mutually accepted conversation.", false);
        var interaction = ++decisionSequence;
        a.Decisions.Begin(now, interaction, DecisionType.SocialDecision, "conversation", null, null,
            new("Mutual invitation", $"{b.Identity.Name} accepted the invitation to talk."),
            DecisionPriority.Important,
            social: new(interaction, recipientId, b.Identity.Name, true, ap, bp, invitation, response!.Value));
        b.Decisions.Begin(now, ++decisionSequence, DecisionType.SocialDecision, "conversation", null, null,
            new("Mutual invitation", $"Accepted an invitation from {a.Identity.Name}."),
            DecisionPriority.Important,
            social: new(interaction, initiatorId, a.Identity.Name, false, ap, bp, invitation, response.Value));
        var until = now + ActivityDuration.Sample(a.Random, 9 + 8 * b.Identity.Personality.Patience,
            a.Identity.Personality.Patience);
        a.Partner = recipientId;
        b.Partner = initiatorId;
        a.CommitmentUntil = b.CommitmentUntil = until;
        a.Stage = b.Stage = "Greeting";
        var familiarA = a.Relationships.GetValueOrDefault(recipientId)?.Conversations > 0;
        var familiarB = b.Relationships.GetValueOrDefault(initiatorId)?.Conversations > 0;
        a.GreetingUntil = b.GreetingUntil = now + (familiarA && familiarB ? 1.2 : 1.8);
        var acceptance = $"Both accepted (p={ap:0.00%}, {bp:0.00%}); holding a reciprocal commitment. ";
        a.Reason = acceptance + (familiarA ? $"Recognizes {b.Identity.Name} from prior meetings." : $"Introduces themself to {b.Identity.Name}.");
        b.Reason = acceptance + (familiarB ? $"Recognizes {a.Identity.Name} from prior meetings." : $"Introduces themself to {a.Identity.Name}.");
        a.Intent = SocialIntent(a, oa);
        b.Intent = SocialIntent(b, ob);
        a.Memory.Remember(now, "greeting", a.Reason, recipientId, null, .55);
        b.Memory.Remember(now, "greeting", b.Reason, initiatorId, null, .55);
        conversationCount++;
        return InvitationOutcome.Accepted;
    }

    /// <summary>Registers an incident and the activity residents can discover in response.</summary>
    /// <param name="kind">
    /// One of <c>breakdown</c>, <c>congestion</c>, <c>gathering</c>, <c>rain</c>, <c>train</c>,
    /// <c>emergency</c>, <c>fight</c> or <c>arrest</c>.
    /// </param>
    /// <param name="title">Description shown to residents and in the event list.</param>
    /// <param name="x">World X coordinate of the event.</param>
    /// <param name="z">World Z coordinate of the event.</param>
    /// <param name="duration">
    /// Lifetime in simulation seconds, greater than 0 and at most 3,600.
    /// A value of 60 becomes 240 for breakdowns and 180 for emergencies.
    /// </param>
    /// <param name="targetId">Optional affected ID. For rain, -1 keeps the shower active until the host clears it.</param>
    /// <returns>The registered event with its assigned ID and expiry.</returns>
    /// <exception cref="ArgumentException">The event category is unknown.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A coordinate or duration is nonfinite, or the duration is out of range.</exception>
    /// <exception cref="InvalidOperationException">The town already has 16 active events.</exception>
    public TownEvent NotifyEvent(string kind, string title, double x, double z, double duration = 60, int? targetId = null) =>
        CreateEvent(kind, title, x, z, duration, targetId, isFallenCargo: false);

    /// <summary>
    /// Applies event lifetimes and capacity limits, retiring old resolved incidents to make room.
    /// </summary>
    /// <param name="kind">Event category used to select the response activity.</param>
    /// <param name="title">Description shown to residents and in the event list.</param>
    /// <param name="x">World X coordinate of the event.</param>
    /// <param name="z">World Z coordinate of the event.</param>
    /// <param name="duration">Requested lifetime in simulation seconds, before category-specific adjustments.</param>
    /// <param name="targetId">Optional affected ID. For rain, -1 keeps the shower active until the host clears it.</param>
    /// <param name="isFallenCargo">Whether the emergency came from the random fallen cargo event.</param>
    /// <returns>The newly registered event.</returns>
    private TownEvent CreateEvent(string kind, string title, double x, double z, double duration, int? targetId, bool isFallenCargo)
    {
        if (kind is not ("breakdown" or "congestion" or "gathering" or "rain" or "train" or "emergency" or "fight" or "arrest"))
            throw new ArgumentException("Unknown town event kind.", nameof(kind));
        if (!double.IsFinite(x) || !double.IsFinite(z) || !double.IsFinite(duration) || duration <= 0 || duration > 3600)
            throw new ArgumentOutOfRangeException(nameof(duration));
        if (duration == 60 && kind == "breakdown") duration = 240;
        if (duration == 60 && kind == "emergency") duration = 180;
        if (EventSummary.Active >= 16) throw new InvalidOperationException("At most 16 simultaneous town events.");
        while (events.Count >= 48)
            RetireEvent(events.Where(e => e.Resolved).MinBy(e => e.Started)!);
        var e = new TownEvent
        {
            Id = $"event-{eventSequence++}", Kind = kind, Title = title, X = x, Z = z,
            // A manually selected shower lasts until the next dry choice.
            // Keep one event id so its bubble cannot return every minute.
            Started = now, Expires = kind == "rain" && targetId == -1 ? double.MaxValue : now + duration,
            TargetId = targetId, IsFallenCargo = isFallenCargo
        };
        RegisterEvent(e);
        return e;
    }

    /// <summary>Resolves each outstanding breakdown for the vehicle after the host confirms repair.</summary>
    /// <param name="vehicleId">ID of the repaired vehicle.</param>
    public void NotifyVehicleRepaired(int vehicleId)
    {
        foreach (var e in events.Where(e => e.Kind == "breakdown" && e.TargetId == vehicleId && !e.Resolved))
            Resolve(e, "Host confirmed physical vehicle repair.");
    }

    /// <summary>Builds a resident's story from current intent and remembered experiences.</summary>
    /// <param name="residentId">ID of the resident to inspect.</param>
    /// <param name="detailed">Whether to include diagnostic sections, decision evidence and the next-choice forecast.</param>
    /// <returns>A story report with the requested level of detail.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="residentId"/> is outside the resident registry.</exception>
    public InspectorReport Inspect(int residentId, bool detailed = true)
    {
        var m = GetMind(residentId);
        var story = new InspectorReport($"person-{residentId}", m.Identity.Name, m.Identity.Occupation, m.Intent.Activity,
            m.Reason, [], m.Goal?.Name ?? (m.OnDuty && m.Intent.AffordanceId is { } site ? byAffordance.GetValueOrDefault(site)?.Name : null),
            RecentMemories(m), StoryReason(m));
        if (!detailed) return story;
        var p = m.Identity.Personality;
        var choices = EvaluateChoices(residentId);
        var history = GetDecisionHistory(residentId);
        var currentAffordance = m.Goal ?? (m.Intent.AffordanceId is not null ? byAffordance.GetValueOrDefault(m.Intent.AffordanceId) : null);
        InspectorRow[] personality =
        [
            Row("Openness", p.Openness), Row("Conscientiousness", p.Conscientiousness), Row("Extraversion", p.Extraversion),
            Row("Agreeableness", p.Agreeableness), Row("Neuroticism", p.Neuroticism), Row("Patience", p.Patience),
            Row("Curiosity", p.Curiosity), Row("Punctuality", p.Punctuality), Row("Generosity", p.Generosity),
            Row("Risk tolerance", p.RiskTolerance), Row("Habit", p.Habit)
        ];
        var memories = m.Memory.Snapshot();
        memories.Reverse(); // Both inspector sections show the newest episode first.
        var current = history.FirstOrDefault(d => d.Outcome == DecisionOutcome.Pending);
        var earlier = current is null ? GetCurrentDecision(residentId) : null;
        return story with { DecisionHistory = history, CurrentDecision = earlier,
            Forecast = Forecast(m, current ?? earlier), Sections =
        [
            new(InspectorSection.LiveChoices, choices.OrderByDescending(c => c.Probability)
                .Select(c => new InspectorRow(byAffordance[c.AffordanceId].Name,
                    InspectorRow.Chance(c.Probability), c.Probability)).ToArray()),
            new("Identity", [new("Home", m.Identity.Home.Name), new("Workplace", m.Identity.Workplace.Name),
                new("Render role (not a policy)", m.Identity.Role),
                new("Vehicle", expanded && m.Identity.VehicleId == PoliceDispatch.Wagon ? "None" : m.Identity.VehicleId?.ToString(CultureInfo.InvariantCulture) ?? "None")]),
            new("Personality", personality),
            new("Needs", [Row("Hunger", m.Needs.Hunger), Row("Fatigue", m.Needs.Fatigue), Row("Social", m.Needs.Social),
                Row("Stimulation", m.Needs.Stimulation), Row("Safety", m.Needs.Safety),
                Row("Work obligation", m.Needs.WorkObligation), Row("Comfort deficit", m.Needs.Comfort)]),
            new("Emotion", [new("Valence", F(m.Emotion.Valence)), Row("Arousal", m.Emotion.Arousal), Row("Stress", m.Emotion.Stress)]),
            new("Affordance effects", currentAffordance is null ? Array.Empty<InspectorRow>() :
                [new("Target", currentAffordance.Name), new("Source", currentAffordance.UsesActivityDefaultEffects ? "Activity-wide defaults" : "Authored catalogue deltas"),
                 new("Executable effects", currentAffordance.Effects)]),
            new("Preferences and schedule", [.. m.Preferences.Select(kv => new InspectorRow(kv.Key, F(kv.Value))),
                .. m.Schedule.Select(s => new InspectorRow(s.Activity, $"{s.StartHour:0.#}–{s.EndHour:0.#}; importance {s.Importance:0.##}"))]),
            new("Priorities and plan", [
                new("Decision order", "Emergency → ongoing conversation → food or rest → current goal → invitation → new activity → idle"),
                new("Plan stage", m.Stage), new("Goal", m.Goal?.Id ?? "None"), new("Commitment until", F(m.CommitmentUntil)),
                new("Tools", m.HasTools.ToString()), .. m.Plan.Select((a, i) => new InspectorRow($"{(i == m.PlanIndex ? "▶" : "·")} {a.Name}",
                    $"{a.AffordanceId}; requires {a.Preconditions}; effects {a.Effects}"))]),
            new("Relationships", m.Relationships.Values.OrderByDescending(r => r.Affinity).Select(r =>
                new InspectorRow(residents[r.OtherId].Name, $"trust {r.Trust:F2}; affinity {r.Affinity:F2}; meetings {r.Conversations}", r.Trust)).ToArray()),
            new("Memory", memories.Select(e => new InspectorRow($"{e.At:F1} · {e.Kind}", e.Text, e.Salience)).ToArray()),
            new(InspectorSection.RememberedDecisions, memories.Where(e => e.Decision is not null)
                .Select(e => DecisionRow(residentId, e, history)).ToArray()),
            new("Information", m.Memory.Information.Values.Select(i => new InspectorRow(i.EventId,
                $"source {i.SourceId?.ToString() ?? "witness"}; confidence {i.Confidence:F2}; learned {i.Learned:F1}", i.Confidence)).ToArray()),
            new("Destination and perception", [new("Stand position", $"{m.Intent.DestinationX:F2}, {m.Intent.DestinationZ:F2}"),
                new("Travel", m.Intent.Travelling.ToString()), new("Physical observation", ObservationOf(residentId)?.MotionState ?? "Absent"),
                new("Discovered affordances", m.Memory.Discovered.Count.ToString(CultureInfo.InvariantCulture)), new("Reasoning", m.Reason)])
        ] };
    }

    /// <summary>
    /// Selects a short explanation for the current action, prioritizing assigned duties,
    /// active encounters, and travel interruptions over general motivations.
    /// </summary>
    /// <param name="m">Resident state containing the current goal, schedule, and needs.</param>
    /// <returns>A description of why the resident is acting or waiting.</returns>
    private string StoryReason(Mind m)
    {
        if (m.OnDuty) return m.Intent.Narrative;
        if (OutdoorStory(m) is { } story) return story;
        if (m.Partner is int partner) return $"Stopped to talk with {residents[partner].Name}.";
        if (m.Stage == "Await repair") return "The car has stalled. The journey can continue once it’s fixed.";
        if (m.Goal is not { } goal) return "Taking a moment to decide what to do next.";
        if (goal.Activity == "assist")
            return m.HasTools ? "Heard that someone needs help and has the tools for the job."
                : "Needs to pick up tools before helping out.";
        if (m.Schedule.Any(s => s.AppliesTo(goal.Activity, hour)))
            return "This stop fits the day’s schedule.";
        if (EffectiveRain && goal.Indoor) return "This stop offers a place out of the rain.";
        return goal.Activity switch
        {
            "eat" when m.Needs.Hunger >= .68 => "Getting hungry and looking for a bite to eat.",
            "eat" => "Stopping for something to eat.",
            "rest" => "Taking a break to get some energy back.",
            "shelter" => "Looking for a comfortable place to settle in.",
            "deliver" => "There’s mail to deliver on today’s rounds.",
            "socialize" => "Looking for a little company.",
            "read" => "Making time for some reading.",
            "work" => "There’s work to do around town.",
            "explore" => "Taking time to explore a familiar part of town.",
            _ => "Following a plan for the day."
        };
    }

    /// <summary>
    /// Selects recent experiences for the story card, resolving known places, events, and companions.
    /// </summary>
    /// <param name="m">Resident whose memory entries are scanned from newest to oldest.</param>
    /// <returns>Up to three descriptions in reverse chronological order.</returns>
    private string[] RecentMemories(Mind m)
    {
        var recent = new List<string>(3);
        for (var i = m.Memory.Count - 1; i >= 0 && recent.Count < 3; i--)
        {
            var entry = m.Memory.EpisodeAt(i);
            var text = entry.Kind switch
            {
                "decision" when entry.Decision is { } decision &&
                    byAffordance.TryGetValue(decision.SelectedAffordanceId, out var place) && place.EventId is null
                    => $"Decided to visit {place.Name}.",
                "information" when entry.EventId is { } id && FindIncident(id) is { } incident =>
                    entry.OtherId is int source ? $"{incident.Title}. Heard from {residents[source].Name}." : $"{incident.Title}.",
                "social" when entry.OtherId is int friend && entry.Text.StartsWith("Conversation completed") =>
                    $"Grew closer to {residents[friend].Name} after a chat.",
                "social" or "saturday" or "grievance" => entry.Text,
                "greeting" when entry.OtherId is int other => $"Greeted {residents[other].Name}.",
                "help" when entry.OtherId is int helper => helper == m.Identity.Id
                    ? "Fixed my vehicle." : $"{residents[helper].Name} fixed my vehicle.",
                "plan" => "Picked up tools at the hardware store.",
                _ => null
            };
            if (!string.IsNullOrWhiteSpace(text)) recent.Add(text);
        }
        return recent.ToArray();
    }

    /// <summary>Combines the vehicle's observed state with its owner's current plans.</summary>
    /// <param name="vehicleId">ID of a vehicle assigned to a resident.</param>
    /// <param name="detailed">Whether to include the owner's decision details, transport stages and relevant incidents.</param>
    /// <returns>The owner's story with the vehicle's identity and observed behavior.</returns>
    /// <exception cref="ArgumentOutOfRangeException">No resident owns the vehicle.</exception>
    public InspectorReport InspectVehicle(int vehicleId, bool detailed = true)
    {
        var owner = residents.FirstOrDefault(r => r.VehicleId == vehicleId) ?? throw new ArgumentOutOfRangeException(nameof(vehicleId));
        var m = minds[owner.Id];
        VehicleSample? v = vehicleObservations.TryGetValue(vehicleId, out var vehicle) ? vehicle : null;
        var ownerReport = Inspect(owner.Id, detailed);
        var story = ownerReport with { Id = $"car-{vehicleId}", Name = $"{owner.Name}'s vehicle", Behavior = v?.State ?? "Not observed" };
        if (!detailed) return story;
        return story with { Sections =
        [
            .. ownerReport.Sections,
            new("Owner", [new("Resident", owner.Name), new("Home", owner.Home.Name), new("Work", owner.Workplace.Name),
                Row("Risk tolerance", owner.Personality.RiskTolerance), Row("Punctuality", owner.Personality.Punctuality),
                Row("Patience", owner.Personality.Patience)]),
            new("Transport intent", [new("Stage", m.Stage), new("Wants vehicle", m.Intent.WantsVehicle.ToString()),
                new("Observed occupant", ObservationOf(owner.Id)?.VehicleId?.ToString() ?? "Walking"),
                new("Parked", v?.Parked.ToString() ?? "Unknown"), new("Broken", v?.Broken.ToString() ?? "Unknown"),
                new("Destination", $"{m.Intent.DestinationX:F2}, {m.Intent.DestinationZ:F2}"),
                new("Physical route", "Host owns A*, road path, parking and IDM; cognition owns errand and transport stages.")]),
            new("Relevant incidents", events.Where(e => e.TargetId == vehicleId).Select(e =>
                new InspectorRow(e.Kind, $"{e.Title}; resolved {e.Resolved}; {e.Resolution}")).ToArray())
        ] };
    }

    /// <summary>Collects world positions and links for a single diagnostic overlay.</summary>
    /// <param name="mode">One of <c>social</c>, <c>perception</c>, <c>occupancy</c>, <c>intent</c>, <c>events</c> or <c>propagation</c>.</param>
    /// <returns>A snapshot of the requested overlay.</returns>
    /// <exception cref="ArgumentException">The overlay mode is unknown.</exception>
    public IntelligenceDebug Debug(string mode)
    {
        var points = new List<DebugPoint>();
        var links = new List<DebugLink>();
        switch (mode)
        {
            case "social":
                foreach (var m in minds)
                    foreach (var r in m.Relationships.Values.Where(r => r.OtherId > m.Identity.Id))
                        links.Add(new(m.Identity.Id, r.OtherId, r.Trust, m.Partner == r.OtherId ? "conversation" : "relationship"));
                break;
            case "perception":
                foreach (var o in observations.Values.Where(o => o.Active && !o.Inside && o.VehicleId is null))
                {
                    points.Add(new("person-" + o.Id, o.X, o.Z, "8-unit perception radius"));
                    foreach (var other in spatial.Nearby(o.X, o.Z, 8).Where(n => n.Id > o.Id))
                        links.Add(new(o.Id, other.Id, 1, "visible"));
                }
                break;
            case "occupancy":
                points.AddRange(affordances.Where(a => a.Slots.Count > 0).Select(a =>
                    new DebugPoint(a.Id, a.X, a.Z, $"{a.Occupancy} present; {a.Slots.Count}/{a.Capacity} reserved")));
                break;
            case "intent":
                points.AddRange(minds.Where(m => m.Goal is not null).Select(m =>
                    new DebugPoint("person-" + m.Identity.Id, m.Intent.DestinationX, m.Intent.DestinationZ, m.Stage + ": " + m.Intent.Activity)));
                break;
            case "events":
            case "propagation":
                points.AddRange(events.Select(e => new DebugPoint(e.Id, e.X, e.Z, $"{e.Kind}: {e.KnownBy} informed; {e.Resolution}")));
                foreach (var m in minds)
                    foreach (var i in m.Memory.Information.Values.Where(i => i.SourceId is not null))
                        links.Add(new(i.SourceId!.Value, m.Identity.Id, i.Confidence, i.EventId));
                break;
            default: throw new ArgumentException("Debug modes: social, perception, occupancy, intent, events, propagation.", nameof(mode));
        }
        return new(mode, points, links, ["Coordinates are safe actor stands; navigation and traffic overlays belong to the physical host."]);
    }

    /// <summary>
    /// Adds daily activities around the resident's shift, honoring fixed staff hours and varying ordinary
    /// routines with the resident's random stream.
    /// </summary>
    /// <param name="mind">Resident whose schedule receives the new entries.</param>
    /// <param name="workplace">Assigned workplace providing opening hours and shift patterns.</param>
    /// <returns>The work entry used to set the resident's personal shift hours.</returns>
    private ScheduleEntry BuildRoutine(Mind mind, SemanticAffordance workplace)
    {
        var identity = mind.Identity;
        var evening = identity.Id % 2 != 0;
        var (start, end) = identity.Role switch
        {
            "newsboy" => (6.5, 14.5),
            "sweeper" => (6, 14),
            "mechanic" => (8, 17),
            "officer" => (7, 16),
            "gardener" => (7, 15),
            "seated" => (10, 13),
            "hopscotch" or "chase" => (9, 15),
            "dogowner" => (8.5, 17),
            "postal" => (7.5, 15.5),
            _ => workplace.Id switch
            {
                "bakery" => (6, 14),
                "hardware" => (7.5, 16),
                "books" => (9.5, 18),
                "school" => (8.5, 14.5),
                "post" => (7.5, 15.5),
                "diner" => evening ? (14, 22) : (6, 14),
                "gas" => evening ? (14, 21) : (7, 15),
                "station" => evening ? (15, 23.5) : (7, 15),
                "barber" => evening ? (10, 18) : (8, 16),
                "pharmacy" => evening ? (13, 21) : (8, 16),
                "theater" => evening ? (15, 23) : (13, 21),
                _ => (8, 16)
            }
        };
        var commercial = identity.Id >= 12 || identity.Role == "postal";
        var opens = commercial ? workplace.Opens : 0;
        var closes = commercial ? workplace.Closes : 24;
        var jitter = mind.Random.Between(-.6, .6);
        var length = end - start + mind.Random.Between(-.35, .35);
        var staff = expanded ? TownStaff.Roster.GetValueOrDefault(identity.Id) : null;
        if (staff != null) (start, end) = (staff.Start, staff.End);
        else
        {
            start = Math.Clamp(Math.Round((start + jitter) * 4) / 4, opens, closes - 2);
            end = Math.Min(closes, Math.Round((start + length) * 4) / 4);
        }
        if (expanded && identity.Role == "mechanic") (start, end) = (workplace.Opens, workplace.Closes);
        if (expanded && identity.Role == "officer") (start, end) = identity.Id == 14 ? (19, 7) : (7, 19);
        var work = new ScheduleEntry(start, end, "work", identity.Role == "seated" ? .3 : .75);
        var breakfast = start >= 12 ? mind.Random.Between(7.2, 9.2) : Math.Clamp(start - 1.1 + mind.Random.Between(-.25, .25), 5, 10);
        var social = start >= 12 ? Math.Clamp(start - 2.4, 10, 17.5) : Math.Clamp(end + .75, 16, 21.75);
        var bedtime = Math.Clamp(Math.Max(21.5, end + .75) + mind.Random.Between(-.45, .45), 21, 23.85);
        if (staff != null)
        {
            breakfast = staff.Leave - .5;
            bedtime = identity.Id == TownStaff.Publican ? 4.25 : 21.5;
            if (identity.Id == TownStaff.Publican) social = 13;
        }
        mind.Schedule.AddRange([new(breakfast, breakfast + (staff == null ? .8 : .5), "eat", .65), work,
            new(social, social + 1.5, "socialize", .7), new(bedtime, staff == null ? breakfast - .6 : breakfast, "rest", 1.25)]);
        if (identity.Role == "postal")
            mind.Schedule.Add(staff != null ? new(10, 16, "deliver", .7) : new(start + .8, end - .8, "deliver", .7));
        return work;
    }

    /// <summary>
    /// Registers the base town's public destinations with their approach points, schedules, capacities and
    /// activity effects.
    /// </summary>
    private void CreatePlaces()
    {
        AddPublic("barber", "Frank’s Barber", "groom", -28.05, -13, 2, 18, 8, 18, true, "haircut", new(Stimulation: -.2));
        AddPublic("pharmacy", "Maplewood Pharmacy", "shelter", -28.05, -3, 4, 12, 8, 21, true, "reassurance and shelter", new(Safety: -.4));
        AddPublic("bakery", "Rose’s Bakery", "eat", -28.05, 7, 4, 12, 6, 18, true, "fresh meal", new(Hunger: -.55));
        AddPublic("hardware", "Harris Hardware", "shop", -6.933, -26.9, 5, 10, 7, 20, true, "tools and supplies");
        AddPublic("books", "The Book Nook", "read", 3.067, -26.9, 3, 22, 9, 19, true, "reading", new(Stimulation: -.55));
        AddPublic("post", "Maplewood Post", "post", 13.067, -26.9, 4, 8, 7, 18, true, "letter posted; purpose");
        AddPublic("police", "Maplewood Police Station", "explore", 13, 37.1, 2, 10, 0, 24, true, "ask at the front desk");
        AddPublic("diner", "Zofia’s Diner", "eat", -.5, expanded ? 34.9 : 37.5, 8, 24, 6, 23, true, "blue-plate meal", new(Hunger: -.6));
        AddPublic("cafe", "Zofia’s outdoor café tables", "socialize", -9, expanded ? 35.65 : 37.6, 6, 26, 7, 22, false,
            "company at the tables and a meal or drink in dry weather", new(Social: -.35));
        AddPublic("theater", "Bijou Theatre", "read", -33, 37.85, 16, 45, 13, 23, true, "cultural stimulation", new(Stimulation: -.6));
        AddPublic("gas", "Miller’s Service Station", "shop", 33, 33.4, 3, 15, 6, 22, true, "supplies");
        AddPublic("station", "Maplewood Station", "explore", -33, -27.95, 8, 20, 0, 24, true, "station news", new(Stimulation: -.3));
        AddPublic("platform", "Maplewood Station platform", "explore", -33, -47.5, 12, 20, 0, 24, false, "meet the arrived train", new(Stimulation: -.3));
        foreach (var home in TownLayout.CottageSites)
            AddPublic(home.Id, $"The {home.Family} home", "shelter", home.Door.X, home.Door.Z,
                8, 15, 0, 24, true, "porch shelter", new(Safety: -.5));
        AddPublic("fountain", "Founders’ Fountain", "explore", 5, 4, 8, 14, 0, 24, false, "watch the fountain", new(Stimulation: -.3));
        AddPublic("clock", "Maplewood Clock Tower", "explore", -7, -9, 6, 10, 0, 24, false, "watch the clock", new(Stimulation: -.25));
        AddPublic("gazebo", "Saturday Bandstand", "socialize", 12, -9, 8, 22, 0, 24, false, "bandstand company", new(Social: -.4));
        AddPublic("newsstand", "Corner Newsstand", "read", -12, 26.8, 3, 9, 6, 19, false, "daily news", new(Stimulation: -.3));
        for (var i = 0; i < GardenBench.Square.Length; i++)
        {
            var bench = GardenBench.Square[i];
            AddPublic(bench.Id, "Park bench " + (i + 1), "rest",
                bench.X + .75 * Math.Sin(bench.Yaw), bench.Z + .75 * Math.Cos(bench.Yaw),
                2, 16, 0, 24, false, "park rest", new(Fatigue: -.35));
        }
        var mailboxes = TownLayout.MailRoute;
        for (var i = 0; i < mailboxes.Length; i++) AddPublic("mailbox-" + i, "Three-cent letter " + (i + 1), "deliver", mailboxes[i].X, mailboxes[i].Z, 1, 5, 6, 20, false, "letter delivered; purpose");
    }

    /// <summary>
    /// Maps a public activity to its physical venue and makes it discoverable by residents passing nearby.
    /// </summary>
    /// <param name="id">Unique key used by plans, discovery and reservations.</param>
    /// <param name="name">Display name shown in the inspector and narratives.</param>
    /// <param name="activity">Activity key used for scoring and default effects.</param>
    /// <param name="x">World X coordinate of the approach point.</param>
    /// <param name="z">World Z coordinate of the approach point.</param>
    /// <param name="capacity">Maximum number of simultaneous reservations.</param>
    /// <param name="duration">Baseline activity duration in simulation seconds.</param>
    /// <param name="opens">Opening time in fractional town hours.</param>
    /// <param name="closes">Closing time in fractional town hours.</param>
    /// <param name="indoor">Whether the host must confirm entry before the resident can perform the activity.</param>
    /// <param name="effects">Description of the benefits shown in the inspector.</param>
    /// <param name="needDeltas">Optional changes to needs, overriding the activity defaults.</param>
    private void AddPublic(string id, string name, string activity, double x, double z, int capacity, double duration,
        double opens, double closes, bool indoor, string effects, NeedDelta? needDeltas = null)
    {
        var index = id switch
        {
            "barber" => 0, "pharmacy" => 1, "bakery" => 2, "hardware" => 3, "books" => 4, "post" => 5,
            "police" => 6, "theater" => 7, "diner" or "cafe" => 8, "gas" => 9,
            "home-0" => 10, "home-1" => 11, "home-2" => 12, "station" or "platform" or "station-wait" => 13,
            "fountain" => 14, "clock" => 15, "gazebo" => 16, "newsstand" => 17,
            _ => id.StartsWith("mailbox-", StringComparison.Ordinal) && int.TryParse(id.AsSpan(8), out var mailbox) ? 18 + mailbox : -1
        };
        var place = index >= 0 ? "place-" + index : id == "play" ? "hall" : id;
        publicAffordances.Add(Add(id, name, place, activity, x, z, capacity, duration, opens, closes, indoor, null,
            id == "platform" ? "Shared physical train schedule is AtPlatform; free capacity" :
            activity == "deliver" ? "Postal occupation; opening hours; free capacity" : "Opening hours; free capacity",
            effects, needDeltas: needDeltas));
        if (id == "platform") publicAffordances[^1].Available = AtPlatform;
    }

    /// <summary>
    /// Registers a destination in the ordered catalog and its ID index, filling in default effects where
    /// needed.
    /// </summary>
    /// <param name="id">Unique key used by plans, discovery and reservations.</param>
    /// <param name="name">Display name shown in the inspector and narratives.</param>
    /// <param name="place">Physical venue key shared by activities at the same location.</param>
    /// <param name="activity">Activity key used for scoring and default effects.</param>
    /// <param name="x">World X coordinate of the approach point.</param>
    /// <param name="z">World Z coordinate of the approach point.</param>
    /// <param name="capacity">Maximum number of simultaneous reservations.</param>
    /// <param name="duration">Baseline activity duration in simulation seconds.</param>
    /// <param name="opens">Opening time in fractional town hours.</param>
    /// <param name="closes">Closing time in fractional town hours.</param>
    /// <param name="indoor">Whether the host must confirm entry before the resident can perform the activity.</param>
    /// <param name="owner">Resident ID for a private destination, or <see langword="null"/> for shared use.</param>
    /// <param name="preconditions">Description of the requirements shown in the inspector.</param>
    /// <param name="effects">Description of the benefits shown in the inspector.</param>
    /// <param name="eventId">ID of the incident that enables this activity, if applicable.</param>
    /// <param name="needDeltas">Optional changes to needs, overriding the activity defaults.</param>
    /// <returns>The registered destination, including the need changes applied on completion.</returns>
    private SemanticAffordance Add(string id, string name, string place, string activity, double x, double z, int capacity,
        double duration, double opens, double closes, bool indoor, int? owner, string preconditions, string effects, string? eventId = null,
        NeedDelta? needDeltas = null)
    {
        var deltas = needDeltas ?? NeedDynamics.DefaultEffects(activity);
        var a = new SemanticAffordance { Id = id, Name = name, PlaceId = place, Activity = activity, X = x, Z = z,
            Capacity = capacity, Duration = duration, Opens = opens, Closes = closes, Indoor = indoor, ResidentId = owner,
            Preconditions = preconditions, Effects = effects + "; " + FormatNeedDeltas(deltas), EventId = eventId,
            NeedDeltas = deltas, UsesActivityDefaultEffects = needDeltas is null };
        affordances.Add(a);
        byAffordance.Add(a.Id, a);
        return a;
    }

    /// <summary>
    /// Registers the incident in perception order and by ID. Adds a response destination,
    /// disabling autonomous visits when a physical controller owns the response.
    /// </summary>
    /// <param name="e">Event to expose to perception and memory lookups.</param>
    private void RegisterEvent(TownEvent e)
    {
        events.Add(e);
        eventsById.Add(e.Id, e);
        eventSummary = null;
        var activity = e.Kind is "breakdown" or "emergency" ? "assist" : e.Kind == "gathering" ? "socialize" : "explore";
        // Road incidents are attended from the nearest sidewalk, never the carriageway center.
        var (x, z) = ResponseStand(e);
        var response = Add("respond-" + e.Id, e.Title, "incident", activity, x, z, e.Kind == "gathering" ? 8 : 2,
            e.Kind == "breakdown" ? 24 : 16, 0, 24, false, null,
            activity == "assist" ? "Known active incident; tools on hand or acquired via GOAP; free capacity" : "Known active incident; free capacity",
            activity == "assist" ? "incident resolved; trust grows" : "information; social satisfaction", e.Id);
        // In the physical town, the garage owns a breakdown through delivery
        // and collection. A volunteer must not release the car mid-tow.
        // The platform owns train visits. Keep the legacy response ID for v2
        // save validation without offering a second way to reserve a visit.
        if (e.Kind is "train" or "fight" or "arrest" || e.Kind == "breakdown" && FaultPriority != null ||
            e.Kind == "gathering" && InviteGathering != null) response.Enabled = false;
        response.Available = response.Enabled && !e.Resolved;
        publicAffordances.Add(response);
    }

    private TownEvent? FindIncident(string id) => eventsById.GetValueOrDefault(id);

    // A resident can resolve an incident before the next resident decides.
    // Invalidate on each event change, including imports and paused weather
    // edits. Track the latest expiry so overlapping showers remain independent.
    private (int Active, double? RainUntil) EventSummary => eventSummary ??= SummarizeEvents();

    /// <summary>
    /// Counts unresolved events and determines when the last overlapping rain event will end.
    /// </summary>
    /// <returns>Active event count and the latest rain expiry in simulation seconds, or no expiry when dry.</returns>
    private (int, double?) SummarizeEvents()
    {
        var active = 0;
        double? rainUntil = null;
        foreach (var e in events)
        {
            if (e.Resolved) continue;
            active++;
            if (e.Kind == "rain" && (!rainUntil.HasValue || e.Expires > rainUntil)) rainUntil = e.Expires;
        }
        return (active, rainUntil);
    }

    /// <summary>
    /// Refreshes response locations, removes expired or inactive reservations and checks operating conditions
    /// before residents choose.
    /// </summary>
    private void UpdateAvailability()
    {
        // Free expired or vacated spots before anyone chooses a destination.
        // This lets earlier residents claim a seat a later resident just left.
        var rain = EffectiveRain;
        foreach (var a in affordances)
        {
            var incident = a.EventId is null ? null : FindIncident(a.EventId);
            if (incident is not null) (a.X, a.Z) = ResponseStand(incident);
            for (var index = a.Slots.Count - 1; index >= 0; index--)
            {
                var slot = a.Slots[index];
                if (slot.Until <= now || !observations.TryGetValue(slot.ResidentId, out var o) || !o.Active)
                    a.Slots.RemoveAt(index);
            }
            a.Available = AvailableAt(a, hour, now, rain, incident);
        }
    }

    /// <summary>
    /// Counts staff heading to work or still in the school, including those on their way out.
    /// The school planner handles pupil desks separately.
    /// </summary>
    /// <param name="teacher">Resident seeking a teaching station.</param>
    /// <param name="job">Candidate school assignment.</param>
    /// <returns>True if an adult can claim or retain one of the two teaching stations.</returns>
    private bool TeachingStationFree(Mind teacher, SemanticAffordance job)
    {
        if (job.Activity != "work" || teacher.Identity.Appearance?.Category == "child") return false;
        if (teacher.Goal == job) return true;
        var taken = 0;
        foreach (var other in minds)
        {
            if (other == teacher || other.Identity.Workplace.Id != "school" ||
                other.Identity.Appearance?.Category == "child") continue;
            if (other.Goal is { Activity: "work", PlaceId: "school" } ||
                ObservationOf(other.Identity.Id) is { Active: true, Inside: true } o && Distance(o.X, o.Z, job.X, job.Z) < .5)
                if (++taken == 2) return false;
        }
        return true;
    }

    /// <summary>
    /// Checks opening hours, train presence, capacity and resident-specific requirements for a destination.
    /// </summary>
    /// <param name="m">Resident considering or renewing the goal.</param>
    /// <param name="a">Destination to check against current conditions.</param>
    /// <returns>True if the activity is available and compatible with this resident.</returns>
    private bool Eligible(Mind m, SemanticAffordance a) => HardFailure(m, a) == EligibilityFailure.None;

    private EligibilityFailure HardFailure(Mind m, SemanticAffordance a)
    {
        // Available already folds in hours and train presence. Report the specific cause first.
        if (!ScheduleEntry.InHours(hour, a.Opens, a.Closes)) return EligibilityFailure.Closed;
        if (a.Id == "platform" && !AtPlatform) return EligibilityFailure.TrainAbsent;
        if (!a.Available) return EligibilityFailure.Unavailable;
        return CompatibilityFailure(m, a, m.HasTools || byAffordance["hardware"].Available);
    }

    private bool Compatible(Mind m, SemanticAffordance a, bool canGetTools) =>
        CompatibilityFailure(m, a, canGetTools) == EligibilityFailure.None;

    private EligibilityFailure CompatibilityFailure(Mind m, SemanticAffordance a, bool canGetTools)
    {
        if (expanded && a.Activity == "work" && m.Identity.Role == "officer") return EligibilityFailure.Occupation;
        if (a.ResidentId is not null && a.ResidentId != m.Identity.Id) return EligibilityFailure.WrongResident;
        if (a.Activity == "work" && m.Decisions.Routines[m.Identity.Appearance?.Category == "child" ?
            RoutineKind.School : RoutineKind.Work] is { } attendance &&
            (attendance == "absent" || attendance == "late" && hour < a.Opens + LateHours))
            return EligibilityFailure.Unavailable;
        if (a.PlaceId == "school" && !TeachingStationFree(m, a)) return EligibilityFailure.Full;
        if (a.Id is "play" or "catch" or "hopscotch" && m.Identity.Appearance?.Category != "child") return EligibilityFailure.Age;
        if (a.Activity == "deliver" && m.Identity.Role != "postal") return EligibilityFailure.Occupation;
        if (a.Activity == "assist")
        {
            if (expanded && m.Identity.Appearance?.Category == "child") return EligibilityFailure.Age;
            if (!canGetTools) return EligibilityFailure.Tools;
        }
        if (a.EventId is not null && !m.Memory.Information.ContainsKey(a.EventId)) return EligibilityFailure.Incident;
        return a.Slots.Count < a.Capacity || a.Slots.Exists(m.OwnsSlot) ? EligibilityFailure.None : EligibilityFailure.Full;
    }

    /// <summary>Checks the resident's priorities in order and stops at the first one that applies.</summary>
    private void Decide(Mind mind, AgentSample observation)
    {
        // ProtectGoal can release a goal before TryChoose records the replacement.
        var hadGoal = mind.Goal is not null;
        if (TryEmergency(mind, observation)) return;
        if (mind.Partner is not null) return;
        if (TryNearbyRelief(mind, observation)) return;
        if (mind.Goal is not null && ProtectGoal(mind, observation)) return;
        if (TrySocial(mind, observation)) return;
        if (TryChoose(mind, observation, hadGoal)) return;
        mind.Intent = Idle(mind, observation);
    }

    /// <summary>
    /// Keeps a commitment or a trip nearing completion from being displaced by
    /// routine alternatives. Urgent needs and emergencies are checked first.
    /// </summary>
    /// <remarks>
    /// A flexible trip gets protection in its last ten town minutes only while
    /// the resident is making progress. A stalled approach can still be reconsidered.
    /// </remarks>
    /// <param name="m">Resident with a current goal.</param>
    /// <param name="observation">Physical state used to assess progress and score alternatives.</param>
    /// <returns>True to keep the goal, or false after releasing it to choose again.</returns>
    private bool ProtectGoal(Mind m, AgentSample observation)
    {
        if (now < m.CommitmentUntil || expanded && m.Goal?.Activity == "assist" ||
            m.Stage is "Ready" or "Perform")
            return true;

        var priority = m.Decisions.Priority;
        var progressing = MakingProgress(m, observation);
        // Standing apart at a landmark does not make a casual visit a fixed appointment.
        if (CommitmentPolicy.ProtectsProgress(priority, m.Slot is { Viewing: false }, progressing) ||
            priority == DecisionPriority.Flexible && progressing && RemainingTravel(m) is <= 10)
            return true;
        // Reconsidering a commitment only needs the utilities. If the goal
        // is released, its eligibility can change before the next draw.
        if (!ActivitySelection.ShouldReplan(ScoreActivities(m, observation), m.Goal!.Id))
        {
            m.Decisions.Reconsidered = true;
            return true;
        }
        Interrupt(m, "Commitment elapsed and a materially stronger need warrants replanning.", true, DecisionOutcome.Abandoned);
        return false;
    }

    /// <summary>
    /// Scores eligible activities the resident has discovered and converts their
    /// utility scores to probabilities. Stable discovery order keeps seeded
    /// choices reproducible across saves.
    /// </summary>
    /// <param name="m">Resident whose needs, preferences and memories supply the scoring context.</param>
    /// <param name="o">Physical origin used for distance and journey estimates.</param>
    /// <param name="temperature">Receives the softmax temperature derived from the town's randomness setting.</param>
    /// <returns>Eligible destinations in stable order with utility scores and selection probabilities.</returns>
    private List<ChoiceEstimate> Evaluate(Mind m, AgentSample o, out double temperature)
    {
        temperature = ActivitySelection.Temperature(randomness);
        return activitySelection.AssignProbabilities(ScoreActivities(m, o), temperature);
    }

    /// <summary>Scores discovered activities in stable order. The next evaluation reuses this buffer.</summary>
    private ReadOnlySpan<ActivityScore> ScoreActivities(Mind m, AgentSample o, EligibilityOption[]? checks = null)
    {
        // Only a real attempt supplies a destination for the draws. Forecasts, previews
        // and the preliminary commitment check keep using typical travel times.
        var sampler = checks is null ? default :
            new EligibilitySampler(seed, m.Identity.Id, decisionSequence + 1, baseRecall, travelVariation);
        var index = 0;
        var scores = activitySelection.ScoreBuffer(m.Memory.Discovered.Count);
        var count = 0;
        var evaluation = new ActivityEvaluation(m.Identity.Personality, m.Needs, m.Schedule, m.Memory,
            hour, sociability, raining: EffectiveRain, expanded: expanded, elapsed: now,
            carrying: m.CarryUntil > now);
        foreach (var id in m.Memory.Discovered.Ordered)
        {
            if (!byAffordance.TryGetValue(id, out var a))
            {
                if (checks is not null) checks[index++] = new(id, id, "unknown", EligibilityFailure.Unavailable);
                continue;
            }
            var failure = HardFailure(m, a);
            if (failure != EligibilityFailure.None)
            {
                if (checks is not null) checks[index++] = new(id, a.Name, a.Activity, failure);
                continue;
            }
            var distance = Distance(o.X, o.Z, a.X, a.Z);
            var trip = a == m.Goal ? default : TravelBudget(m, a, distance, hour);
            if (!trip.Fits) failure = EligibilityFailure.Infeasible;
            else if (a != m.Goal && !CanJoinResponse(a, o, now, hour, m.HasTools)) failure = EligibilityFailure.Response;
            if (failure != EligibilityFailure.None)
            {
                if (checks is not null) checks[index++] = new(id, a.Name, a.Activity, failure,
                    Mean: trip.Mean, Limit: trip.Limit, Constraint: trip.Constraint);
                continue;
            }
            var travel = trip.Mean ?? CalendarTravel(m, distance);
            var familiarity = m.Memory.Familiarity(id);
            if (checks is not null)
            {
                var priority = CommitmentPolicy.Classify(DecisionType.ProbabilisticChoice, a.Activity, id, in m.Needs);
                var option = sampler.Check(new(id, a.Name, a.Activity,
                    Protected: priority != DecisionPriority.Flexible, Nearby: distance <= 18, Familiarity: familiarity,
                    Mean: trip.Mean, Limit: trip.Limit, Constraint: trip.Constraint));
                checks[index++] = option;
                if (!option.Passed) continue;
                travel = option.Sample ?? travel;
            }
            scores[count++] = evaluation.Estimate(a, distance, m.Preferences.GetValueOrDefault(a.Activity),
                ClockAdvances ? travel : 0, familiarity);
        }
        return scores[..count];
    }

    /// <summary>
    /// Samples an activity using the resident's random stream and distinguishes
    /// a free choice from replanning after an earlier goal.
    /// </summary>
    /// <param name="m">Resident making the choice.</param>
    /// <param name="observation">Physical state used to score the available activities.</param>
    /// <param name="hadGoal">Whether the resident had a goal at the start of this decision cycle.</param>
    /// <returns>True if the resident started a goal.</returns>
    private bool TryChoose(Mind m, AgentSample observation, bool hadGoal)
    {
        if (AwaitingDispute(m.Identity.Id)) return false;
        // ProtectGoal scored the old destination while it was reserved. After release
        // it must pass the same travel and response checks as every other option.
        var checks = new EligibilityOption[m.Memory.Discovered.Count];
        var temperature = ActivitySelection.Temperature(randomness);
        m.Choices = activitySelection.AssignProbabilities(ScoreActivities(m, observation, checks), temperature);
        if (m.Choices.Count == 0 && !Array.Exists(checks, static c => c.HardPassed))
        {
            m.Reason = "No known activity passed the hard rules.";
            return false;
        }
        var eligibility = new EligibilityTrace(baseRecall, travelVariation, ClockAdvances, Array.AsReadOnly(checks));
        if (ActivitySelection.Sample(m.Choices, m.Random) is not { } sample)
        {
            m.Reason = "No activity came to mind and fit the available time. Waiting until the next decision cycle.";
            m.Decisions.Wait(now, ++decisionSequence, m.Reason, eligibility);
            return false;
        }
        var source = hadGoal ? DecisionSource.Replanning : DecisionSource.FreeChoice;
        StartDecision(m, sample, temperature, source, eligibility);
        return m.Goal is not null;
    }

    /// <summary>
    /// Records the sampled choice and its alternatives before starting the goal
    /// so a failed start remains visible as an abandoned decision.
    /// </summary>
    /// <param name="m">Resident whose most recent evaluation supplied the candidates.</param>
    /// <param name="sample">Chosen destination, random draw and winning probability interval.</param>
    /// <param name="temperature">Softmax temperature used to compute the recorded probabilities.</param>
    /// <param name="source">Whether the draw was a free choice or a reconsideration.</param>
    /// <param name="eligibility">Results of the checks that produced the candidate list.</param>
    private void StartDecision(Mind m, SampledChoice sample, double temperature, DecisionSource source,
        EligibilityTrace? eligibility = null)
    {
        var choice = sample.Choice;
        var site = byAffordance[choice.AffordanceId];
        var reason = $"Softmax selected {choice.Activity} (utility {choice.Utility:F2}, probability {choice.Probability:0.00%}); needs, traits, schedule and travel cost contributed.";
        m.Decisions.BeginSample(now, ++decisionSequence, source, temperature, sample, m.Choices, reason, site.EventId,
            CommitmentPolicy.Classify(DecisionType.ProbabilisticChoice, site.Activity, site.Id, in m.Needs), eligibility);
        if (!StartGoal(m, site, reason, DecisionType.ProbabilisticChoice, null))
            m.Decisions.End(now, DecisionOutcome.Abandoned, "The selected activity could not be started.");
    }

    /// <summary>
    /// Checks eligibility and the availability of every planned stop before
    /// reserving the destination and starting navigation.
    /// </summary>
    /// <param name="m">Resident who will own the plan and its reservation.</param>
    /// <param name="a">Final destination, which can require a preliminary stop for tools.</param>
    /// <param name="reason">Explanation to display while the resident pursues the goal.</param>
    /// <param name="type">Decision mechanism that initiated the plan.</param>
    /// <param name="trigger">Rule evidence, or <see langword="null"/> for an already recorded sampled choice.</param>
    /// <returns>True if eligibility and prerequisite checks allowed the plan to start.</returns>
    private bool StartGoal(Mind m, SemanticAffordance a, string reason, DecisionType type, DecisionTrigger? trigger)
    {
        if (!Eligible(m, a)) return false;
        var plan = GoapPlanner.Plan(a, byAffordance["hardware"], m.HasTools, out var expanded);
        plannerExpansions += expanded;
        if (plan.Count == 0 || plan.Any(p => !byAffordance[p.AffordanceId].Available)) return false;
        if (type != DecisionType.ProbabilisticChoice)
            m.Decisions.Begin(now, ++decisionSequence, type, a.Activity, a.Id, a.Name, trigger!,
                CommitmentPolicy.Classify(type, a.Activity, a.Id, in m.Needs));
        Reserve(m, a, now + 120);
        m.Goal = a;
        m.HasRidden = false;
        m.RideMoved = false;
        m.Plan = plan;
        m.PlanIndex = 0;
        m.Stage = "Navigate";
        m.PerformUntil = 0;
        m.GoalStarted = now;
        m.InitialTravel = null;
        m.CommitmentUntil = now + 6 + 12 * m.Identity.Personality.Conscientiousness + 8 * m.Identity.Personality.Patience;
        m.Reason = reason;
        if (observations.TryGetValue(m.Identity.Id, out var observation)) Execute(m, observation);
        return true;
    }

    private const double GoalTimeLimit = 240;

    /// <summary>
    /// Records a closed or timed-out goal as abandoned before attempting
    /// an eligible indoor alternative as a separate decision.
    /// </summary>
    /// <param name="m">Resident abandoning the current goal.</param>
    /// <param name="site">Key of the original destination, used to select an indoor alternative.</param>
    /// <param name="o">Physical state for the idle intent, or <see langword="null"/> when absent.</param>
    private void LeaveUnavailableGoal(Mind m, string site, AgentSample? o)
    {
        var shelter = site switch
        {
            "cafe" => "diner",
            "hall" or "play" or "catch" or "hopscotch" => "library",
            _ => null
        };
        var reason = now - m.GoalStarted > GoalTimeLimit ? "The trip exceeded the 240-second time limit." :
            "This stop is no longer available. Deciding where to go next.";
        Interrupt(m, reason, false, DecisionOutcome.Abandoned);
        m.Intent = Idle(m, o);
        if (shelter is not null && byAffordance[shelter] is { Available: true } indoors && Eligible(m, indoors))
        {
            m.Memory.Discovered.Add(shelter);
            var cause = EffectiveRain && NeedsDryWeather(site) ? "Rain closed the outdoor activity." : reason;
            StartGoal(m, indoors, "Moving indoors after the outdoor activity closed.", DecisionType.ReactiveDecision,
                new("Indoor fallback", $"{cause} Moving inside to {indoors.Name}.", Eligibility: "An indoor space was available."));
        }
    }

    /// <summary>
    /// Advances a conversation or plan using the resident's observed position.
    /// A normal activity requires arrival and time spent performing it before
    /// the resident receives its benefits.
    /// </summary>
    /// <param name="m">Resident whose social commitment or current plan should advance.</param>
    /// <param name="o">Current physical state used to verify proximity, travel and entry.</param>
    private void Execute(Mind m, AgentSample o)
    {
        if (m.Partner is int partner)
        {
            if (!observations.TryGetValue(partner, out var other) || !other.Active || other.Inside || other.VehicleId is not null ||
                Distance(o.X, o.Z, other.X, other.Z) > 4)
                Interrupt(m, "Conversation interrupted by physical separation.", false);
            else if (now >= m.CommitmentUntil) CompleteConversation(m, minds[partner]);
            else
            {
                if (m.Stage == "Greeting" && now >= m.GreetingUntil)
                {
                    var counterpart = minds[partner];
                    m.Stage = counterpart.Stage = "Conversation";
                    Share(m, counterpart);
                    Share(counterpart, m);
                    m.Memory.Remember(now, "social", $"Talking with {counterpart.Identity.Name} after greeting.", partner, null, .65);
                    counterpart.Memory.Remember(now, "social", $"Talking with {m.Identity.Name} after greeting.", m.Identity.Id, null, .65);
                    counterpart.Intent = SocialIntent(counterpart, other);
                }
                m.Intent = SocialIntent(m, o);
            }
            return;
        }
        if (m.Goal is null) { m.Intent = Idle(m, o); return; }
        if (m.Stage == "Await fresh observation")
        {
            m.Plan = GoapPlanner.Plan(m.Goal, byAffordance["hardware"], m.HasTools, out var expanded);
            plannerExpansions += expanded;
            m.PlanIndex = 0;
            m.GoalStarted = now;
            m.Stage = "Navigate";
            m.Reason = "Reload discarded transient navigation; replanning from fresh physical observations.";
        }
        if (!m.Goal.Available || now - m.GoalStarted > GoalTimeLimit)
        {
            LeaveUnavailableGoal(m, m.Goal.Id, o);
            return;
        }
        // A resident renews the same claim every tick. Replacing its value in
        // the list avoids allocating a Reservation and leaves earlier snapshots
        // unchanged. If the claim expired, check capacity before reclaiming it.
        var ownReservation = m.Goal.Slots.FindIndex(m.OwnsSlot);
        if (ownReservation < 0)
        {
            if (!Eligible(m, m.Goal)) { Interrupt(m, "Reservation lost; retry utility selection.", false, DecisionOutcome.Abandoned); return; }
            Reserve(m, m.Goal, now + 30);
        }
        else m.Goal.Slots[ownReservation] = new(m.Identity.Id, now + 30);
        if (m.PlanIndex >= m.Plan.Count) { Finish(m); return; }
        var action = m.Plan[m.PlanIndex];
        var target = byAffordance[action.AffordanceId];
        if (!target.Available)
        {
            Interrupt(m, "GOAP prerequisite location closed.", false, DecisionOutcome.Abandoned);
            return;
        }
        if (action.Name.StartsWith("Navigate", StringComparison.Ordinal))
        {
            if (Navigate(m, o, target)) { m.PlanIndex++; m.Stage = "Ready"; m.PerformStarted = now; }
            else m.InitialTravel ??= RemainingTravel(m);
            return;
        }
        if (action.Name == "Acquire tools")
        {
            if (!Navigate(m, o, target)) return;
            if (!target.Slots.Exists(m.OwnsSlot))
            {
                if (target.Slots.Count >= target.Capacity) { m.Reason = "Supply shop is full; waiting without asserting GOAP effects."; return; }
                target.Slots.Add(new(m.Identity.Id, now + 12));
            }
            if (!o.Inside) { m.Intent = Intent(m, target, false, true, false, null, "entering"); return; }
            if (m.Stage != "Acquire")
            {
                m.Stage = "Acquire";
                m.PerformUntil = now + ActivityDuration.Sample(m.Random, 4, m.Identity.Personality.Patience);
            }
            m.Intent = Intent(m, target, false, true, false, null, "shopping");
            if (now >= m.PerformUntil)
            {
                m.HasTools = true;
                target.Slots.RemoveAll(m.OwnsSlot);
                m.PlanIndex++;
                m.Stage = "Navigate";
                m.InitialTravel = null;
                m.Memory.Remember(now, "plan", "Acquired tools after physically reaching the supply shop.", null, null, .6);
            }
            return;
        }
        if (target.Id is "catch" or "hopscotch")
        {
            if (m.Stage == "Perform" || !Navigate(m, o, target)) return;
            if (m.Stage != "Ready") { m.Stage = "Ready"; m.PerformStarted = now; }
            if (now - m.PerformStarted > 45) Interrupt(m, "No playmate arrived in time.", false, DecisionOutcome.Abandoned);
            else m.Intent = Intent(m, target, false, false, false, null, "waiting");
            return;
        }
        // A continuing performance replaces the temporary arrival intent in this step.
        if (!Navigate(m, o, target, reportArrival: m.Stage != "Perform")) return;
        if (target.Indoor && !o.Inside) { m.Intent = Intent(m, target, false, true, false, null, "entering"); return; }
        if (m.Stage != "Perform")
        {
            m.Stage = "Perform";
            m.PerformStarted = now;
            if (m.Slot is not null) m.SlotGesture = SlotActivity(m, target);
            m.PerformUntil = now + ActivityDuration.Sample(m.Random, target.Duration,
                m.Identity.Personality.Patience, m.SlotGesture);
            if (m.SlotGesture == "reading" && Carrying(m) == "newspaper")
                m.CarryUntil = Math.Max(m.CarryUntil, m.PerformUntil + .1);
            m.CommitmentUntil = Math.Max(m.CommitmentUntil, m.PerformUntil);
        }
        m.Intent = Intent(m, target, false, target.Indoor, false, null, PerformanceGesture(m, target));
        if (now >= m.PerformUntil)
        {
            var completedIntent = m.Intent with { ActionProgress = 1, Inside = false, Narrative = $"Completed {target.Activity} at {target.Name}." };
            ApplyEffects(m, target);
            m.PlanIndex++;
            Finish(m);
            m.Intent = completedIntent;
        }
    }

    internal Func<int, double, double, bool>? BicycleUnhelpful { get; set; }

    /// <summary>
    /// Updates the host's travel instructions for walking, boarding, driving or leaving a vehicle. Arrival
    /// requires a matching physical observation.
    /// </summary>
    /// <param name="m">Resident whose travel stage and intent are updated.</param>
    /// <param name="o">Observed position, motion and vehicle occupancy.</param>
    /// <param name="target">Current stop in the plan, which may be the supply shop.</param>
    /// <param name="reportArrival">Whether to publish an arrival intent before the next action begins.</param>
    /// <returns>True when the resident is out of the vehicle and within the stop's arrival tolerance.</returns>
    private bool Navigate(Mind m, AgentSample o, SemanticAffordance target, bool reportArrival = true)
    {
        // A slide rider moves with the action. Validate the previous physical pose before
        // advancing the next frame rather than repeatedly walking back to the ladder.
        var (x, z) = Destination(m, target, m.Stage == "Perform" ? m.Intent.ActionProgress : 0);
        var distance = Distance(o.X, o.Z, x, z);
        if (o.VehicleId is int observedVehicle)
        {
            if (!vehicleObservations.TryGetValue(observedVehicle, out var occupied) || occupied.OwnerId != m.Identity.Id)
            {
                m.Stage = "Await vehicle observation";
                m.Intent = Intent(m, target, true, false, true, observedVehicle, "driving");
                return false;
            }
            if (!m.HasRidden)
            {
                m.HasRidden = true;
                m.RideOriginX = occupied.X;
                m.RideOriginZ = occupied.Z;
            }
            m.RideMoved |= !occupied.Parked || Math.Abs(occupied.Speed) >= .15 ||
                Distance(occupied.X, occupied.Z, m.RideOriginX, m.RideOriginZ) > 2;
            if (occupied.Parked && Math.Abs(occupied.Speed) < .15 && m.RideMoved)
            {
                m.Stage = "Exit vehicle";
                m.Intent = Intent(m, target, true, false, false, observedVehicle, "exiting");
            }
            else
            {
                m.Stage = occupied.Broken ? "Await repair" : "Drive / park";
                m.Intent = Intent(m, target, true, false, true, observedVehicle, "driving");
            }
            return false;
        }
        if (distance < (m.Slot is not null ? .025 : target.Id == "shift-2" ? .12 : 1.25)
            && (!o.Moving || o.Inside && target.Indoor) && (!o.Inside || target.Indoor))
        {
            if (reportArrival) m.Intent = Intent(m, target, false, target.Indoor, false, null, "arrived");
            return true;
        }
        if (m.HasRidden || m.Stage is "Exit vehicle" or "Walk last leg" || distance <= 35 ||
            m.Identity.VehicleId is not int vehicleId || !vehicleObservations.TryGetValue(vehicleId, out var vehicle) ||
            !vehicle.Active || vehicle.Broken || vehicle.OwnerId != m.Identity.Id || expanded && vehicleId == PoliceDispatch.Wagon ||
            BicycleUnhelpful?.Invoke(vehicleId, x, z) == true)
        {
            m.Stage = m.HasRidden || m.Stage is "Exit vehicle" or "Walk last leg" ? "Walk last leg" : "Navigate";
            m.Intent = Intent(m, target, true, false, false, null, "walking");
            return false;
        }
        var walkToCar = Distance(o.X, o.Z, vehicle.X, vehicle.Z);
        // Driver boards at the curb stand; the host owns the actual occupant transition.
        m.Stage = walkToCar <= 7 && vehicle.Parked && Math.Abs(vehicle.Speed) < .15 ? "Board vehicle" : "Walk to vehicle";
        m.Intent = ReuseIntent(m, m.Goal?.Activity ?? target.Activity, m.GoalNarrative, x, z,
            true, false, true, vehicle.Id, null, target.Id, m.Stage == "Board vehicle" ? "boarding" : "walking", m.CommitmentUntil, m.PlanView);
        return false;
    }

    /// <summary>
    /// Marks the goal complete, reinforces the activity preference, and releases
    /// the reservation before the resident can choose another goal.
    /// </summary>
    /// <param name="m">Resident who finished the final action. A newspaper purchase may start a reading trip.</param>
    private void Finish(Mind m)
    {
        if (m.Goal is null) return;
        m.Decisions.End(now, DecisionOutcome.Completed, $"Finished the activity at {m.Goal.Name}.");
        var purchasedPaper = expanded && m.Goal.Id == "newsstand" && !EffectiveRain;
        m.Memory.Remember(now, "activity", $"Completed {m.Goal.Activity} at {m.Goal.Id}; observed arrival and duration elapsed.", null, m.Goal.EventId, .6);
        m.Preferences[m.Goal.Activity] = Math.Clamp(m.Preferences.GetValueOrDefault(m.Goal.Activity) + .03, -1, 1);
        Release(m);
        m.Goal = null;
        m.Stage = "Idle";
        m.PlanIndex = m.Plan.Count;
        m.CommitmentUntil = now;
        m.NextThink = Math.Max(m.NextThink, now + .7);
        m.Reason = "Goal completed through observed navigation and timed performance; free to reconsider.";
        m.Intent = Idle(m, ObservationOf(m.Identity.Id));
        if (purchasedPaper) FindReadingSeat(m);
    }

    /// <summary>Applies the activity's need changes and accompanying improvement in mood and stress.</summary>
    /// <param name="m">Resident who completed the activity.</param>
    /// <param name="d">Signed changes to the resident's unmet needs.</param>
    private static void Satisfy(Mind m, NeedDelta d)
    {
        m.Needs = NeedDynamics.Apply(in m.Needs, d);
        m.Emotion = EmotionDynamics.AfterSatisfaction(in m.Emotion);
    }

    /// <summary>Applies the completed activity's need changes, item exchanges and incident outcomes.</summary>
    /// <param name="m">Resident who performed the activity.</param>
    /// <param name="a">Destination supplying the effects and any associated incident.</param>
    private void ApplyEffects(Mind m, SemanticAffordance a)
    {
        Satisfy(m, CompletionEffects(a, m.SlotGesture, m.Intent.Gesture));
        if (m.SlotGesture == "eating" && a.Id != "cafe") { m.CarriedItem = ""; m.CarryUntil = now; }
        var carried = ItemReceived(a.Id);
        if (carried.Length > 0) { m.CarriedItem = carried; m.CarryUntil = now + 55 + m.Identity.Personality.Habit * 65; }
        if (expanded && a.Id == "hardware") m.HasTools = true;
        if (a.Activity == "assist" && m.HasTools && a.EventId is { } incidentId && FindIncident(incidentId) is { } e)
        {
            Resolve(e, $"Assistance completed by {m.Identity.Name} after a GOAP tool check, physical arrival and {m.PerformUntil - m.PerformStarted:0}s of work.");
            if (e.TargetId is int motor && e.Kind == "emergency")
                foreach (var related in events.Where(incident => !incident.Resolved && incident.Kind == "breakdown" && incident.TargetId == motor))
                    Resolve(related, $"Cascaded engine emergency repaired by {m.Identity.Name}; host may clear Broken.");
            if (e.TargetId is int target && e.Kind == "breakdown" && vehicleObservations.TryGetValue(target, out var v) &&
                v.OwnerId >= 0 && v.OwnerId < minds.Length)
            {
                UpdateRelationship(minds[v.OwnerId], m, .2, conversation: false);
                minds[v.OwnerId].Memory.Remember(now, "help", $"{m.Identity.Name} repaired my vehicle; host may now clear Broken.", m.Identity.Id, e.Id, .9);
            }
        }
    }

    /// <summary>
    /// Advances need levels using the previous intent and then adjusts emotions to the new levels.
    /// </summary>
    /// <param name="m">Resident whose needs and mood are updated.</param>
    /// <param name="observed">Latest physical state, or the default sample for an absent resident.</param>
    /// <param name="dt">Simulation seconds to advance.</param>
    /// <param name="crowdCount">Nearby resident count for the crowding response.</param>
    /// <param name="raining">Whether rain is in effect after local weather overrides.</param>
    /// <param name="blend">Fraction of the emotional response to apply this tick.</param>
    private void UpdateNeeds(Mind m, in AgentSample observed, double dt, int crowdCount, bool raining, double blend)
    {
        var workingHours = false;
        foreach (var entry in m.Schedule)
            if (entry.AppliesTo("work", hour)) { workingHours = true; break; }

        var traits = m.Identity.Personality;
        m.Needs = NeedDynamics.Advance(in m.Needs, traits, in observed, m.Intent, m.OnDuty, workingHours, dt, crowdCount, raining);
        // Emotions respond to the new needs before any activity can change them.
        m.Emotion = EmotionDynamics.Advance(in m.Emotion, in m.Needs, traits, blend);
    }

    /// <summary>
    /// Discovers nearby destinations, witnesses local incidents and town-wide announcements, and learns news
    /// from a conversation partner.
    /// </summary>
    /// <param name="m">Resident whose discoveries and event knowledge may change.</param>
    /// <param name="o">Resident position used for range checks.</param>
    private void Perceive(Mind m, AgentSample o)
    {
        foreach (var a in publicAffordances)
            if (Distance(o.X, o.Z, a.X, a.Z) <= 18 && a.EventId is null) m.Memory.Discovered.Add(a.Id);
        foreach (var e in events)
            if (!e.Resolved && (e.Kind is "rain" or "train" || Distance(o.X, o.Z, e.X, e.Z) <= 18))
                knowledge.Witness(m.Memory, e, now);
        foreach (var other in spatial.Nearby(o.X, o.Z, 8))
        {
            perceptionCandidates++;
            if (other.Id == o.Id) continue;
            if (m.Stage == "Conversation" && m.Partner == other.Id) Share(minds[other.Id], m);
        }
    }

    /// <summary>
    /// Approaches nearby neighbors in resident ID order until a greeting starts or the initiator stops
    /// trying.
    /// </summary>
    /// <param name="m">Prospective initiator with a social need and invitation cooldown.</param>
    /// <param name="o">Physical state used to check eligibility and find neighbors.</param>
    /// <returns>True if both residents accepted a conversation.</returns>
    private bool TrySocial(Mind m, AgentSample o)
    {
        if (now < m.NextInvitationAt || !ConversationPolicy.ShouldInitiate(in o, m.Needs.Social, sociability)) return false;
        foreach (var other in spatial.Nearby(o.X, o.Z, ConversationPolicy.Range).Where(n => n.Id != o.Id).OrderBy(n => n.Id))
        {
            var outcome = Invite(o.Id, other.Id);
            if (outcome == InvitationOutcome.Accepted) return true;
            if (outcome == InvitationOutcome.Hesitated || AwaitingDispute(o.Id)) break;
        }
        return false;
    }

    /// <summary>
    /// Considers known calls for help while protecting critical commitments and
    /// ongoing assistance. A friend's eligible call takes priority, and roadside
    /// volunteers must already be nearby, on foot, and carrying tools.
    /// </summary>
    /// <param name="m">Resident whose commitments, knowledge and friendships influence the response.</param>
    /// <param name="o">Observed location and travel mode used to check whether the resident can help.</param>
    /// <returns>True when the resident starts a response plan.</returns>
    private bool TryEmergency(Mind m, AgentSample o)
    {
        if (m.Decisions.Priority == DecisionPriority.Critical || m.Goal?.Activity == "assist") return false;
        TownEvent? call = null;
        SemanticAffordance? response = null;
        string? friend = null;
        foreach (var incident in events)
        {
            if (incident.Resolved || incident.Kind is not ("breakdown" or "emergency") ||
                !m.Memory.Information.ContainsKey(incident.Id)) continue;
            var site = byAffordance["respond-" + incident.Id];
            var roadside = incident.Kind == "breakdown";
            if (roadside)
            {
                // Only equipped, nearby adults on foot can volunteer. The physical
                // garage disables this response while it owns a tow and repair.
                if (!expanded || !m.HasTools || m.Partner is not null || o.Inside || o.VehicleId is not null ||
                    Distance(o.X, o.Z, site.X, site.Z) > 18) continue;
            }
            else if (Distance(o.X, o.Z, incident.X, incident.Z) >= 22) continue;
            if (!Eligible(m, site) || !CanJoinResponse(site, o, now, hour, m.HasTools)) continue;

            // These event targets are vehicle IDs. Resolve the observed owner
            // before consulting the volunteer's own relationship history.
            var owner = incident.TargetId is int vehicleId && vehicleObservations.TryGetValue(vehicleId, out var vehicle)
                && vehicle.Active ? vehicle.OwnerId : -1;
            var knownFriend = owner >= 0 && owner < population && owner != m.Identity.Id &&
                CommitmentPolicy.IsFriend(m.Relationships.GetValueOrDefault(owner));
            if (!knownFriend)
            {
                if (call is not null || (roadside ? !CanYield(m)
                    : m.Identity.Personality.Generosity + m.Identity.Personality.RiskTolerance < .6)) continue;
            }
            call = incident;
            response = site;
            if (knownFriend)
            {
                friend = residents[owner].Name;
                break;
            }
        }
        if (call is null || response is null) return false;
        var reason = friend is not null ? $"A friend, {friend}, needs help with a vehicle nearby." :
            call.Kind == "breakdown" ? "A stalled motor nearby needs the tools I carry." :
            "A nearby emergency needs immediate help.";
        var rule = friend is not null ? "Helping a friend" :
            call.Kind == "breakdown" ? "Roadside assistance" : "Emergency assistance";
        Interrupt(m, reason, true);
        return StartGoal(m, response, reason, DecisionType.EmergencyOverride,
            new(rule, $"{reason} {call.Title}", EventId: call.Id,
                Eligibility: m.HasTools ? "The resident was close enough to help and had tools." :
                    "The resident was close enough to help and could collect tools first."));
    }

    private void Share(Mind source, Mind recipient) =>
        knowledge.Share(source.Identity, source.Memory, recipient.Memory, now);

    /// <summary>
    /// Exchanges news, strengthens both relationships and releases both commitments. A nearby crowd can
    /// prompt a gathering.
    /// </summary>
    /// <param name="a">Participant whose location is used to check for a potential gathering.</param>
    /// <param name="b">Conversation partner who shares the completion and cooldown.</param>
    private void CompleteConversation(Mind a, Mind b)
    {
        Share(a, b);
        Share(b, a);
        UpdateRelationship(a, b, .08);
        UpdateRelationship(b, a, .08);
        foreach (var m in new[] { a, b })
        {
            m.Decisions.End(now, DecisionOutcome.Completed, $"Finished talking with {residents[m.Partner!.Value].Name}.");
            m.Needs = NeedDynamics.AfterConversation(in m.Needs);
            m.Emotion = EmotionDynamics.AfterConversation(in m.Emotion);
            m.Cooldowns[m.Partner!.Value] = now + 25 + 35 * m.Identity.Personality.Habit;
            m.Memory.Remember(now, "social", $"Conversation completed with {residents[m.Partner.Value].Name}; trust strengthened.", m.Partner, null, .7);
            m.Partner = null;
            m.Stage = "Idle";
            m.CommitmentUntil = now;
            m.NextThink = now + 1;
            m.Intent = Idle(m, ObservationOf(m.Identity.Id));
        }
        if (!QuietHours && eventFrequency > 0 && EventSummary.Active < 16 &&
            observations.TryGetValue(a.Identity.Id, out var observation) && spatial.Nearby(observation.X, observation.Z, 8).Count() >= 4 &&
            cascadeCooldown.GetValueOrDefault("gathering") <= now)
        {
            cascadeCooldown["gathering"] = now + 90;
            ProposeGathering("Neighbors linger around a lively conversation", observation.X, observation.Z);
        }
    }

    private void UpdateRelationship(Mind a, Mind b, double amount, bool conversation = true) =>
        RelationshipDynamics.Update(a.Relationships, a.Identity.Id, b.Identity.Id, amount, now, conversation);

    /// <summary>
    /// Releases the plan and reservations and ends both sides of a conversation.
    /// When <paramref name="keepDuty"/> is set, the controlling duty and its
    /// decision remain active.
    /// </summary>
    /// <param name="m">Resident whose current plan is being cleared.</param>
    /// <param name="reason">Explanation for the resident and any affected partner.</param>
    /// <param name="memory">Whether to remember the interruption of an active goal or activity.</param>
    /// <param name="outcome">Outcome recorded for the displaced decision.</param>
    /// <param name="keepDuty">Whether to preserve the controller's duty and the associated decision.</param>
    private void Interrupt(Mind m, string reason, bool memory, DecisionOutcome outcome = DecisionOutcome.Interrupted,
        bool keepDuty = false)
    {
        if (!keepDuty)
        {
            m.Decisions.End(now, outcome, reason);
            // Once the owner is gone, its later release will be ignored. A
            // returning resident must be free to consider another activity.
            m.OnDuty = false;
        }
        if (m.Partner is int partner)
        {
            var other = minds[partner];
            other.Decisions.End(now, DecisionOutcome.Interrupted, reason);
            other.Partner = null;
            other.Stage = "Idle";
            other.CommitmentUntil = now;
            other.Cooldowns[m.Identity.Id] = now + 15;
            other.Reason = reason;
            other.Intent = Idle(other, ObservationOf(partner));
            m.Cooldowns[partner] = now + 15;
            m.Partner = null;
        }
        if (memory && (m.Goal is not null || m.Stage != "Idle"))
            m.Memory.Remember(now, "interruption", reason, null, m.Goal?.EventId, .8);
        Release(m);
        m.Goal = null;
        // Existing intents can retain the old plan view. Replace a populated
        // plan without clearing its contents, and leave an empty plan alone.
        if (m.Plan.Count > 0) m.Plan = [];
        m.PlanIndex = 0;
        m.Stage = "Idle";
        m.CommitmentUntil = now;
        m.Reason = reason;
    }

    /// <summary>
    /// Clears activity and play assignments and removes the resident's claims at the goal and tool shop.
    /// </summary>
    /// <param name="m">Resident whose reservations should be released.</param>
    private void Release(Mind m)
    {
        m.Lunch = false;
        m.Playmate = null;
        m.Slot = null;
        m.SlotGesture = null;
        // Only the current goal and its tool shop prerequisite can hold claims.
        // Check those two lists directly to keep release independent of town size.
        if (m.Goal is null) return;
        m.Goal.Slots.RemoveAll(m.OwnsSlot);
        byAffordance["hardware"].Slots.RemoveAll(m.OwnsSlot);
    }

    /// <summary>
    /// Ages memories and relationships since the last review and removes expired news and social cooldowns.
    /// </summary>
    /// <param name="m">Resident whose previous decay time determines the interval.</param>
    private void Decay(Mind m)
    {
        var delta = Math.Max(0, now - m.LastDecay);
        m.LastDecay = now;
        m.Memory.Decay(now, delta);
        RelationshipDynamics.Decay(m.Relationships, now, delta, decayIds);
        knowledge.Expire(m.Memory, now);
        decayIds.Clear();
        foreach (var (id, until) in m.Cooldowns)
            if (until < now) decayIds.Add(id);
        foreach (var id in decayIds) m.Cooldowns.Remove(id);
    }

    private bool QuietHours => expanded && (hour >= 22 || hour < 6);

    // A car still reporting a fault after repair must not reopen that incident.
    // A new random fault only needs to exclude cars with an active breakdown.
    private bool HasBreakdown(int vehicleId, bool includeResolved)
    {
        foreach (var e in events)
            if (e.Kind == "breakdown" && e.TargetId == vehicleId && (includeResolved || !e.Resolved)) return true;
        return false;
    }

    /// <summary>
    /// Expires incidents, detects weather, train and vehicle changes, updates congestion and samples
    /// spontaneous events.
    /// </summary>
    /// <param name="dt">Simulation seconds used for queue timers and random event probability.</param>
    /// <param name="previousElapsed">Elapsed simulation seconds before the tick, used to detect a platform arrival.</param>
    private void UpdateEvents(double dt, double previousElapsed)
    {
        foreach (var e in events.Where(e => !e.Resolved && now >= e.Expires))
            Resolve(e, e.Kind == "breakdown" ? "Expired: roadside service fallback; host must acknowledge before restoring physical vehicle." : "Incident naturally expired.");
        foreach (var e in events.Where(e => e.Resolved && now - e.Expires > 300).ToArray())
            RetireEvent(e);
        if (events.Count > 48)
        {
            foreach (var e in events.Where(e => e.Resolved).OrderBy(e => e.Started).Take(events.Count - 48).ToArray())
            {
                RetireEvent(e);
            }
        }
        if (weather == "rain") AnnounceRain();
        else if (WeatherOverride != null)
            foreach (var e in events.Where(e => e.Kind == "rain" && !e.Resolved && e.TargetId == -1)) Resolve(e, "Weather cleared.");
        var platformArrival = AtPlatform && !ScheduledTrain.AtPlatform(previousElapsed);
        if (platformArrival && EventSummary.Active < 16)
        {
            trainUntil = ScheduledTrain.CurrentDeparture(now);
            NotifyEvent("train", ScheduledTrain.Title(QuietHours),
                -33, -47.5, Math.Max(1, trainUntil - now));
            if (!QuietHours && eventFrequency > 0 && EventSummary.Active < 16)
                ProposeGathering("Families gather at Maplewood Station", -33, -47.5, station: true);
        }
        // Resolve faults in id order for deterministic replays, without sorting
        // and copying the entire fleet into a temporary array on every step.
        for (var id = 0; id < vehicleCapacity; id++)
        {
            if (!vehicleObservations.TryGetValue(id, out var v)) continue;
            if (v.Active && v.Broken && !HasBreakdown(v.Id, includeResolved: true))
            {
                if (EventSummary.Active >= 16) break;
                var e = NotifyEvent("breakdown", "A stalled motor needs a neighbor's help", v.X, v.Z, 240, v.Id);
                if (v.OwnerId >= 0 && v.OwnerId < minds.Length) knowledge.Witness(minds[v.OwnerId].Memory, e, now);
                if (eventFrequency > 0 && random.Next() < .2 && EventSummary.Active < 16)
                    NotifyEvent("emergency", "A leaking motor needs urgent attention", v.X, v.Z, 180, v.Id);
            }
        }
        UpdateTrafficQueue(dt);
        if (eventFrequency > 0 && dt > 0 && EventSummary.Active < 8 && random.Next() < RandomEventChance(dt, eventFrequency))
        {
            var site = publicAffordances[randomIndex(publicAffordances.Count)];
            StartRandomEvent(site, random.Next());
        }
    }

    /// <summary>
    /// Attempts a vehicle fault, fallen cargo incident or gathering subject to fleet availability and quiet
    /// hours.
    /// </summary>
    /// <param name="site">Public destination for a gathering or cargo incident.</param>
    /// <param name="hazard">Uniform draw in [0, 1) selecting the event category or a quiet outcome.</param>
    private void StartRandomEvent(SemanticAffordance site, double hazard)
    {
        if (hazard < .38)
        {
            var candidates = vehicleObservations.Values.Where(v => HasDriver(v) && !v.Broken &&
                !HasBreakdown(v.Id, includeResolved: false))
                .GroupBy(v => FaultPriority?.Invoke(v.Id) ?? 1)
                .Where(group => group.Key > 0).MaxBy(group => group.Key)?.OrderBy(v => v.Id).ToArray() ?? [];
            if (candidates.Length > 0)
            {
                var v = candidates[randomIndex(candidates.Length)];
                var e = NotifyEvent("breakdown", "A worn fan belt brings a motor to a halt", v.X, v.Z, FaultPriority == null ? 240 : 3600, v.Id);
                if (v.OwnerId >= 0 && v.OwnerId < minds.Length) knowledge.Witness(minds[v.OwnerId].Memory, e, now);
                if (random.Next() < .3 && FaultPriority == null && EventSummary.Active < 16)
                    NotifyEvent("emergency", "Smoke from a stalled engine needs immediate attention", v.X, v.Z, 180, v.Id);
            }
            else if (!QuietHours) ProposeGathering("Neighbors stop to catch up", site.X, site.Z);
        }
        else if (!QuietHours)
        {
            // Leave [.52, .66) quiet. Halving cargo calls must not add gatherings or consume another draw.
            if (hazard < .52)
                CreateEvent("emergency", "A neighbor calls for help with fallen cargo", site.X, site.Z, 180, null, isFallenCargo: true);
            else if (hazard >= .66) ProposeGathering("Neighbors swap stories", site.X, site.Z);
        }
    }

    /// <summary>Converts the town's event rate to a probability for a single simulation step.</summary>
    /// <param name="dt">Length of the step in simulation seconds.</param>
    /// <param name="frequency">Rate multiplier relative to one event per half hour of town time.</param>
    /// <returns>Probability of triggering a random event attempt during the step.</returns>
    internal static double RandomEventChance(double dt, double frequency) =>
        1 - Math.Exp(-dt * frequency * TownSimulation.TownHoursPerSecond / .5);

    /// <summary>
    /// Moves response points away from road centers, taking the target vehicle's position and heading into
    /// account when available.
    /// </summary>
    /// <param name="incident">Incident that residents may approach on foot.</param>
    /// <returns>World X and Z coordinates for the response destination.</returns>
    private (double X, double Z) ResponseStand(TownEvent incident)
    {
        ReadOnlySpan<double> roadX = expanded && incident.Z is >= 39 and <= 70
            ? [-TownLayout.OuterAvenue, -47, -20, 20, 47, TownLayout.OuterAvenue]
            : [-47, -20, 20, 47];
        ReadOnlySpan<double> roadZ = expanded ? TownLayout.DistrictRoads : [-43, -20, 20, 43];
        if (incident.Kind is not ("breakdown" or "emergency") || incident.TargetId is not int id ||
            !vehicleObservations.TryGetValue(id, out var vehicle))
        {
            var sx = incident.X;
            var sz = incident.Z;
            foreach (var road in roadX)
                if (Math.Abs(sx - road) < 3) sx = road + (sx < 0 ? 5.1 : -5.1);
            foreach (var road in roadZ)
                if (Math.Abs(sz - road) < 3) sz = road + (sz < 0 ? 5.1 : -5.1);
            return (sx, sz);
        }
        static double Nearest(double value, ReadOnlySpan<double> roads)
        {
            var closest = roads[0];
            foreach (var road in roads)
                if (Math.Abs(value - road) < Math.Abs(value - closest)) closest = road;
            return closest;
        }
        static double Side(double offset, double fallback) => Math.Abs(offset) > .05 ? Math.Sign(offset) : fallback >= 0 ? 1 : -1;
        var sin = Math.Sin(vehicle.Yaw);
        var cos = Math.Cos(vehicle.Yaw);
        double x, z;
        if (Math.Abs(sin) > Math.Abs(cos))
        {
            var road = Nearest(vehicle.Z, roadZ);
            x = vehicle.X;
            z = road + Side(vehicle.Z - road, sin) * 5.1;
            var crossing = Nearest(x, roadX);
            if (Math.Abs(x - crossing) < 3.5) x = crossing + Side(x - crossing, sin) * 5.1;
        }
        else
        {
            var road = Nearest(vehicle.X, roadX);
            x = road + Side(vehicle.X - road, -cos) * 5.1;
            z = vehicle.Z;
            var crossing = Nearest(z, roadZ);
            if (Math.Abs(z - crossing) < 3.5) z = crossing + Side(z - crossing, cos) * 5.1;
        }
        var along = (x - vehicle.X) * sin + (z - vehicle.Z) * cos;
        var lateral = (x - vehicle.X) * cos - (z - vehicle.Z) * sin;
        if (Math.Abs(along) < 3.5 && Math.Abs(lateral) < 1.45)
        {
            x += sin * 4;
            z += cos * 4;
        }
        return (x, z);
    }

    private int randomIndex(int count) => Math.Min(count - 1, (int)(random.Next() * count));

    /// <summary>
    /// Removes the incident and its response destination, clears residents' knowledge and abandons
    /// outstanding response plans.
    /// </summary>
    /// <param name="e">Resolved incident leaving the event registry.</param>
    private void RetireEvent(TownEvent e)
    {
        events.Remove(e);
        eventsById.Remove(e.Id);
        eventSummary = null;
        if (byAffordance.Remove("respond-" + e.Id, out var a)) { affordances.Remove(a); publicAffordances.Remove(a); }
        foreach (var m in minds)
        {
            m.Memory.Information.Remove(e.Id);
            m.Memory.Discovered.Remove("respond-" + e.Id);
            if (m.Goal?.EventId == e.Id) Interrupt(m, "Resolved incident retired from the bounded event registry.", false, DecisionOutcome.Abandoned);
        }
    }

    /// <summary>
    /// Records the outcome, closes the response destination and releases all of its reservations.
    /// </summary>
    /// <param name="e">Incident that has ended.</param>
    /// <param name="resolution">Explanation retained until the incident is retired.</param>
    private void Resolve(TownEvent e, string resolution)
    {
        e.Resolved = true;
        eventSummary = null;
        e.Resolution = resolution;
        if (byAffordance.TryGetValue("respond-" + e.Id, out var a)) { a.Available = false; a.Slots.Clear(); }
    }

    /// <summary>
    /// Builds the physical instructions for the current stop, including action progress, pose and any
    /// delivery mailbox.
    /// </summary>
    /// <param name="m">Resident whose plan and commitment supply the instructions.</param>
    /// <param name="target">Current destination or prerequisite stop.</param>
    /// <param name="travelling">Whether to move toward the destination.</param>
    /// <param name="inside">Whether the actor should enter or stay indoors.</param>
    /// <param name="vehicle">Whether the actor needs a vehicle for this leg.</param>
    /// <param name="vehicleId">Vehicle to use or exit, if applicable.</param>
    /// <param name="gesture">Requested action pose, adjusted for sleeping or sorting mail.</param>
    /// <returns>The current intent, reusing the previous instance when all fields match.</returns>
    private AgentIntent Intent(Mind m, SemanticAffordance target, bool travelling, bool inside, bool vehicle, int? vehicleId, string gesture)
    {
        var progress = m.Stage == "Perform" ? Math.Clamp((now - m.PerformStarted) / Math.Max(.001, m.PerformUntil - m.PerformStarted), 0, 1) : 0;
        int? mailbox = target.Activity == "deliver" && target.Id.StartsWith("mailbox-", StringComparison.Ordinal) &&
            int.TryParse(target.Id.AsSpan(8), out var index) && index is >= 0 and < 6 ? index : null;
        if (gesture == "delivering" && mailbox is null) gesture = "sorting";
        var (x, z) = Destination(m, target, progress);
        return ReuseIntent(m, m.Goal?.Activity ?? target.Activity, m.GoalNarrative, x, z, travelling, inside, vehicle, vehicleId,
            m.Partner, target.Id, target.Id.StartsWith("bed-", StringComparison.Ordinal) && m.Stage == "Perform" ? "sleeping" : gesture,
            m.CommitmentUntil, m.PlanView, progress, mailbox);
    }

    /// <summary>
    /// Reuses the previous intent only when its fields match, including the exact floating-point values and
    /// the plan reference.
    /// </summary>
    /// <param name="m">Resident holding the cached intent.</param>
    /// <param name="activity">Activity requested by the resident.</param>
    /// <param name="narrative">Reason for the current instructions.</param>
    /// <param name="x">World X coordinate of the requested destination.</param>
    /// <param name="z">World Z coordinate of the requested destination.</param>
    /// <param name="travelling">Whether the resident should travel.</param>
    /// <param name="inside">Whether the resident should be indoors.</param>
    /// <param name="vehicle">Whether the resident wants to use a vehicle.</param>
    /// <param name="vehicleId">Vehicle to use or exit, if applicable.</param>
    /// <param name="partnerId">Conversation partner's resident ID, if any.</param>
    /// <param name="affordanceId">Destination key for the current stop, if any.</param>
    /// <param name="gesture">Physical action to display.</param>
    /// <param name="until">Commitment deadline in elapsed simulation seconds.</param>
    /// <param name="plan">Read-only view of the resident's planned actions.</param>
    /// <param name="progress">Fraction of the current action completed.</param>
    /// <param name="mailbox">Index of the mailbox receiving a delivery, if applicable.</param>
    /// <returns>The matching cached intent or a new instance stored for the next tick.</returns>
    private static AgentIntent ReuseIntent(Mind m, string activity, string narrative, double x, double z,
        bool travelling, bool inside, bool vehicle, int? vehicleId, int? partnerId, string? affordanceId,
        string gesture, double until, IReadOnlyList<PlannedAction> plan, double progress = 0, int? mailbox = null)
    {
        if (m.GeneratedIntent is { } old && old.Activity == activity && old.Narrative == narrative &&
            SameNumber(old.DestinationX, x) && SameNumber(old.DestinationZ, z) &&
            old.Travelling == travelling && old.Inside == inside && old.WantsVehicle == vehicle &&
            old.VehicleId == vehicleId && old.PartnerId == partnerId && old.AffordanceId == affordanceId &&
            old.Gesture == gesture && SameNumber(old.CommitmentUntil, until) && ReferenceEquals(old.Plan, plan) &&
            SameNumber(old.ActionProgress, progress) && old.MailboxIndex == mailbox)
            return old;
        return m.GeneratedIntent = new(activity, narrative, x, z, travelling, inside, vehicle, vehicleId,
            partnerId, affordanceId, gesture, until, plan, progress, mailbox);

        static bool SameNumber(double a, double b) =>
            BitConverter.DoubleToInt64Bits(a) == BitConverter.DoubleToInt64Bits(b);
    }

    private AgentIntent SocialIntent(Mind m, AgentSample o) =>
        ReuseIntent(m, m.Stage == "Greeting" ? "greeting" : "conversation", m.Reason, o.X, o.Z, false, false, false, null,
            m.Partner, null, m.Stage == "Greeting" ? "greeting" : "talking", m.CommitmentUntil, []);
    private AgentIntent Idle(Mind m, AgentSample? o) =>
        new("idle", m.Reason, o?.X ?? m.Identity.Home.X, o?.Z ?? m.Identity.Home.Z, false, false, false,
            o?.VehicleId, null, null, "idle", now, m.PlanView);

    /// <summary>Maps the chosen activity and the resident’s work role to a default gesture.</summary>
    /// <param name="m">Resident whose role distinguishes work actions.</param>
    /// <param name="activity">Activity key from the current plan.</param>
    /// <returns>The gesture identifier, falling back to <c>looking</c> for an unknown activity.</returns>
    private static string Gesture(Mind m, string activity) => activity switch
    {
        "assist" => "repairing", "deliver" => "delivering", "rest" => "seated", "socialize" => "talking", "eat" => "eating",
        "read" => "reading", "work" => m.Identity.Role switch
        {
            "sweeper" => "sweeping", "gardener" => "watering", "mechanic" => "repairing", "officer" => "directing",
            "newsboy" => "selling", "hopscotch" => "hopscotch", "chase" => "playing", "dogowner" => "petting",
            "postal" => "sorting", _ => "working"
        },
        _ => "looking"
    };
    private Mind GetMind(int id) => id >= 0 && id < minds.Length ? minds[id] : throw new ArgumentOutOfRangeException(nameof(id));
    private bool EffectiveRain => weather == "rain" || WeatherOverride == "rain";
    private bool AtPlatform => ScheduledTrain.AtPlatform(now);
    private static double Distance(double x, double z, double tx, double tz) => Math.Sqrt((x - tx) * (x - tx) + (z - tz) * (z - tz));
    private static string FormatNeedDeltas(NeedDelta d) => string.Join("; ",
        new (string Label, double Value)[] { ("hunger", d.Hunger), ("fatigue", d.Fatigue), ("social", d.Social),
            ("stimulation", d.Stimulation), ("safety", d.Safety), ("work obligation", d.WorkObligation), ("comfort", d.Comfort) }
        .Where(item => item.Value != 0).Select(item => item.Label + " " + item.Value.ToString("+0.##;-0.##;0", CultureInfo.InvariantCulture)));
    private static string F(double value) => value.ToString("0.000", CultureInfo.InvariantCulture);
    private static InspectorRow Row(string label, double value) => new(label, F(value), value);
}
