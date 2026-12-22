using System.Globalization;
using System.Text.Json;
using PhysicalTrainSchedule = Americana.Simulation.TrainSchedule;

namespace Americana.Simulation.Intelligence;

public sealed partial class IntelligenceWorld
{
    // Most perception passes rediscover the same places. Only a real change in
    // membership needs a fresh ordinal sort for the next choice or memory export.
    private sealed class Discoveries
    {
        private readonly HashSet<string> ids = new(StringComparer.Ordinal);
        private string[]? ordered;
        public string[] Ordered => ordered ??= ids.Order(StringComparer.Ordinal).ToArray();
        public int Count => ids.Count;
        public bool Contains(string id) => ids.Contains(id);
        public void Add(string id) { if (ids.Add(id)) ordered = null; }
        public void Remove(string id) { if (ids.Remove(id)) ordered = null; }
        public void Clear() { ids.Clear(); ordered = null; }
        public void UnionWith(IEnumerable<string> others)
        {
            foreach (var id in others) Add(id);
        }
    }

    /// <summary>
    /// Holds the state <see cref="IntelligenceWorld"/> uses to make decisions for one resident
    /// and track their progress toward a goal.
    /// </summary>
    /// <remarks>
    /// Each mind holds the resident's identity and seeded random stream, along with their needs,
    /// emotions, schedule, preferences, relationships, memories, and knowledge of the town.
    /// It tracks the current goal, plan step, and commitment timing. The world uses physical
    /// observations to advance the plan and updates <see cref="Intent"/> to guide the resident's actions.
    /// </remarks>
    private sealed class Mind(ResidentIdentity identity, SeededRandom random)
    {
        public ResidentIdentity Identity { get; } = identity;
        public SeededRandom Random { get; } = random;
        public NeedState Needs = new(.2, .2, .3, .2, .05);
        public EmotionState Emotion = new(.1, .2, .1);
        public Dictionary<string, double> Preferences { get; } = [];
        public List<ScheduleEntry> Schedule { get; } = [];
        public Dictionary<int, Relationship> Relationships { get; } = [];
        public List<MemoryEntry> Memories { get; } = [];
        public Dictionary<string, KnownInformation> Information { get; } = [];
        public Discoveries Discovered { get; } = new();
        public Dictionary<int, double> Cooldowns { get; } = [];
        public List<ChoiceEstimate> Choices { get; set; } = [];
        public Predicate<ReservationSlot> OwnsSlot { get; } = slot => slot.ResidentId == identity.Id;
        public SemanticAffordance? Goal { get; set; }
        public TownLayout.ActivitySlot? Slot { get; set; }
        public string? SlotGesture { get; set; }
        public List<PlannedAction> Plan { get; set; } = [];
        private List<PlannedAction>? planViewSource;
        private IReadOnlyList<PlannedAction>? planView;
        private string? narrativeStage, narrativeReason;
        private string goalNarrative = "";
        // Multiple intents can share one read-only view while the plan is current.
        // Replacing the list gives the next plan its own view and keeps old intents intact.
        public IReadOnlyList<PlannedAction> PlanView
        {
            get
            {
                if (!ReferenceEquals(planViewSource, Plan))
                {
                    planViewSource = Plan;
                    planView = Plan.AsReadOnly();
                }
                return planView!;
            }
        }
        public string GoalNarrative
        {
            get
            {
                if (narrativeStage != Stage || narrativeReason != Reason)
                {
                    narrativeStage = Stage;
                    narrativeReason = Reason;
                    goalNarrative = $"{Stage}: {Reason}";
                }
                return goalNarrative;
            }
        }
        public int PlanIndex { get; set; }
        public string Stage { get; set; } = "Idle";
        public double PerformUntil { get; set; }
        public double PerformStarted { get; set; }
        public double CommitmentUntil { get; set; }
        public double NextThink { get; set; }
        public double GoalStarted { get; set; }
        public double LastDecay { get; set; }
        public bool HasTools { get; set; }
        public string CarriedItem { get; set; } = "";
        public double CarryUntil { get; set; }
        public bool HasRidden { get; set; }
        public bool RideMoved { get; set; }
        public double RideOriginX { get; set; }
        public double RideOriginZ { get; set; }
        public bool OnDuty, Lunch;
        public int? Playmate { get; set; }
        public int? Partner { get; set; }
        public double GreetingUntil { get; set; }
        public string Reason { get; set; } = "Discovering the neighborhood.";
        public AgentIntent? GeneratedIntent { get; set; }
        // An inactive resident's idle intent usually changes only in timestamp.
        // Keep the latest time separately until a caller requests the full record.
        // A new assignment (including a host duty) always ends this reuse.
        public double? InactiveAt { get; set; }
        public AgentIntent Intent
        {
            get;
            set { field = value; InactiveAt = null; }
        } = new("idle", "Awaiting physical observation", 0, 0, false, false, false, null, null, null, "", 0, []);
        public double IntentUntil => InactiveAt ?? Intent.CommitmentUntil;
    }

    private readonly int seed;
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
    private double[] choiceWeights = new double[32];
    private readonly List<int> decayIds = [];
    private readonly List<string> informationIds = [];
    private readonly Mind[] minds;
    private readonly record struct CognitionContext(Mind Mind, AgentSample Observation);
    private readonly BehaviorNode<CognitionContext> cognitionTree;
    private double now;
    private double hour = 15.5;
    private double randomness = 1;
    private double sociability = 1;
    private double eventFrequency = 1;
    private string weather = "clear";
    private int population;
    private int eventSequence;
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
    public TrainSchedule Train => new(15.25, AtPlatform, trainUntil, NextPlatformTransition());
    public void SetFocus(double x, double z)
    {
        if (!double.IsFinite(x) || !double.IsFinite(z)) throw new ArgumentOutOfRangeException(nameof(x));
        focus = (x, z);
    }
    public IntelligenceMetrics Metrics => new(observations.Values.Count(o => o.Active), residents.Count(r => r.VehicleId is not null),
        cognitiveUpdates, plannerExpansions, perceptionCandidates, conversationCount,
        affordances.Sum(a => a.Slots.Count), minds.Sum(m => m.Memories.Count), minds.Sum(m => m.Relationships.Count),
        minds.Sum(m => m.Information.Count), EventSummary.Active);

    public IntelligenceWorld(int seed = 1946, int capacity = 300, int vehicleCapacity = 80, bool expanded = false)
    {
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
        this.expanded = expanded;
        this.vehicleCapacity = vehicleCapacity;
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
        (double X, double Z)[] legacyWork = [(-12, 26.8), (-25.5, 10.5), (38, 35), (-14.6, 15), (10.5, 10.5), (-12, 38.5), (-11, 39.6), (25.4, 4), (9, 7), (11, 7), (-14.7, -14.7), (14.8, -27)];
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
        for (var id = 0; id < capacity; id++)
        {
            var rng = new SeededRandom(SeededRandom.Derive(seed, id));
            var p = new Personality(rng.Next(), rng.Next(), rng.Next(), rng.Next(), rng.Next(),
                rng.Next(), rng.Next(), rng.Next(), rng.Next(), rng.Next(), rng.Next());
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
                Needs = new(rng.Between(.12, .65), rng.Between(.1, .6), rng.Between(.1, .7), rng.Between(.15, .6), .05),
                // The staff at Harris Hardware and Miller's carry their own work kits.
                HasTools = expanded && (work.Id == byAffordance["hardware"].PlaceId || work.Id == byAffordance["gas"].PlaceId),
                NextThink = id % 20 * .07
            };
            foreach (var activity in new[] { "eat", "rest", "socialize", "read", "explore", "work", "deliver", "assist", "shelter" })
                mind.Preferences[activity] = rng.Between(-.5, .5);
            var shift = BuildRoutine(mind, workplace);
            var bed = Add($"bed-{id}", home.Name, homeStand.PlaceId, "rest", home.X, home.Z, 1,
                expanded ? 60 + p.Habit * 100 : 35, 0, 24, true, id, "Own apartment", "sleep in own apartment");
            var job = Add($"shift-{id}", role == "postal" ? work.Name + " · sorting letters" : work.Name, work.Id, "work",
                work.X, work.Z, 1, 18, shift.StartHour, shift.EndHour, id >= 12 || role == "postal", id,
                "Own workplace; personal shift opening hours", "purpose");
            mind.Discovered.UnionWith([bed.Id, job.Id, "police", "hardware", "fountain", "clock", "bench-0", "diner", "cafe"]);
            if (expanded)
            {
                mind.Discovered.Add($"bench-{id % 6}");
                if (appearance.Category == "child") mind.Discovered.UnionWith(["play", "hall", "school", "catch", "hopscotch"]);
                if (id % 4 == 1) mind.Discovered.Add("station-wait");
                if (id % 3 == 2) mind.Discovered.UnionWith(["market", "library"]);
            }
            mind.Intent = Idle(mind, null);
        }
        // The first running branch wins. An emergency can preempt a commitment,
        // but an ordinary errand is scored only after existing duties are checked.
        cognitionTree = new ReactiveSelector<CognitionContext>("Society reactive root",
            new BehaviorLeaf<CognitionContext>("Emergency assistance", c => TryEmergency(c.Mind, c.Observation) ? BehaviorStatus.Running : BehaviorStatus.Failure),
            new BehaviorLeaf<CognitionContext>("Reciprocal social commitment", c => c.Mind.Partner is not null ? BehaviorStatus.Running : BehaviorStatus.Failure),
            new BehaviorLeaf<CognitionContext>("Visible open food store", c => TryVisibleFood(c.Mind, c.Observation) ? BehaviorStatus.Running : BehaviorStatus.Failure),
            new ReactiveSequence<CognitionContext>("Committed GOAP sequence",
                new BehaviorLeaf<CognitionContext>("Has goal", c => c.Mind.Goal is not null ? BehaviorStatus.Success : BehaviorStatus.Failure),
                new BehaviorLeaf<CognitionContext>("Protect or reconsider", ProtectGoal)),
            new BehaviorLeaf<CognitionContext>("Mutual invitation", c => TrySocial(c.Mind, c.Observation) ? BehaviorStatus.Running : BehaviorStatus.Failure),
            new BehaviorLeaf<CognitionContext>("Softmax goal and GOAP", c => { Choose(c.Mind, c.Observation); return c.Mind.Goal is not null ? BehaviorStatus.Running : BehaviorStatus.Failure; }),
            new BehaviorLeaf<CognitionContext>("Idle fallback", c => { c.Mind.Intent = Idle(c.Mind, c.Observation); return BehaviorStatus.Success; }));
    }

    public void Configure(string key, double value)
    {
        if (!double.IsFinite(value)) throw new ArgumentOutOfRangeException(nameof(value));
        switch (key)
        {
            case "randomness": randomness = Math.Clamp(value, 0, 3); break;
            case "sociability": sociability = Math.Clamp(value, 0, 3); break;
            case "eventFrequency": eventFrequency = Math.Clamp(value, 0, 3); break;
            default: throw new ArgumentException("Supported settings: randomness, sociability, eventFrequency.", nameof(key));
        }
    }

    /// <summary>Observe the physical world, then update needs and choose intentions in resident order.</summary>
    public void Step(double dt, double elapsed, double hour, string weather, int population,
        IReadOnlyList<AgentObservation> agents, IReadOnlyList<VehicleObservation> vehicles, IReadOnlyList<int>? crowdCounts = null)
    {
        ArgumentNullException.ThrowIfNull(agents);
        ArgumentNullException.ThrowIfNull(vehicles);
        var previousElapsed = BeginStep(dt, elapsed, hour, weather, population, crowdCounts);
        foreach (var agent in agents) Observe(AgentSample.From(agent));
        foreach (var vehicle in vehicles) Observe(VehicleSample.From(vehicle));
        UpdateMinds(dt, previousElapsed, crowdCounts);
    }

    // The town already captured value samples. Use the same validation and
    // decisions as Step without building public observation objects for every tick.
    internal void StepSamples(double dt, double elapsed, double hour, string weather, int population,
        AgentSample[] agents, VehicleSample[] vehicles, IReadOnlyList<int>? crowdCounts)
    {
        var previousElapsed = BeginStep(dt, elapsed, hour, weather, population, crowdCounts);
        foreach (var agent in agents) Observe(agent);
        foreach (var vehicle in vehicles) Observe(vehicle);
        UpdateMinds(dt, previousElapsed, crowdCounts);
    }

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
        observations.Clear();
        vehicleObservations.Clear();
        return previousElapsed;
    }

    private void Observe(AgentSample a)
    {
        if (a.Id < 0 || a.Id >= minds.Length || !double.IsFinite(a.X) || !double.IsFinite(a.Z)) return;
        observations.Set(a.Id, a.Active && a.Id >= population ? a with { Active = false } : a);
    }

    private void Observe(VehicleSample v)
    {
        if (v.Id >= 0 && v.Id < vehicleCapacity && double.IsFinite(v.X) && double.IsFinite(v.Z) &&
            double.IsFinite(v.Speed) && double.IsFinite(v.Yaw))
            vehicleObservations.Set(v.Id, v);
    }

    // A missing resident id means the host supplied no position. A default
    // value sample would incorrectly put that resident at the town origin.
    private AgentSample? ObservationOf(int id) => observations.TryGetValue(id, out var sample) ? sample : null;

    private void UpdateMinds(double dt, double previousElapsed, IReadOnlyList<int>? crowdCounts)
    {
        spatial.Rebuild(observations.Values);
        if (crowdCounts is null) spatial.FillCrowds(localCrowds, observations.Values);
        UpdateEvents(dt, previousElapsed);
        UpdateAvailability();
        var raining = EffectiveRain;
        var emotionBlend = 1 - Math.Exp(-dt / 18);
        // Execute current intentions every step; perception and new decisions can run less often at a distance.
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
            if (Inspecting?.Invoke(mind.Identity.Id) == true)
            {
                // A physical controller owns the assignment. Officers and
                // passengers can still hear town news while on duty.
                if (now >= mind.NextThink)
                {
                    mind.NextThink = now + 1;
                    Perceive(mind, observation);
                    Decay(mind);
                }
                continue;
            }
            if (mind.OnDuty)
            {
                if (now >= mind.NextThink)
                {
                    mind.NextThink = now + 1;
                    Perceive(mind, observation);
                    Decay(mind);
                    if (mind.Intent.Activity is not ("nightwalk" or "pupil" or "recess" or "band" or "police" or "custody" or "daypost" or "shopkeeper") &&
                        mind.Identity.Id != TownStaff.Publican &&
                        !observation.Inside && TryEmergency(mind, observation)) mind.OnDuty = false;
                }
                continue;
            }
            var onDuty = expanded && mind.Identity.Role == "mechanic" && byAffordance["shift-2"].Available;
            if (onDuty && mind.Goal?.Id != "shift-2")
            {
                Interrupt(mind, "Opening the service station.", false);
                StartGoal(mind, byAffordance["shift-2"], "Tending the pumps during the service station’s opening hours.");
            }
            else Execute(mind, observation);
            if (now < mind.NextThink) continue;
            cognitiveUpdates++;
            var lod = focus is { } camera && Distance(camera.X, camera.Z, observation.X, observation.Z) > 65 ? 5 :
                focus is { } nearby && Distance(nearby.X, nearby.Z, observation.X, observation.Z) > 35 ? 2.5 : 0;
            mind.NextThink = now + Math.Max(lod, observation.Inside ? 3.5 : observation.VehicleId is not null ? 2.5 : .8 + mind.Identity.Id % 7 * .1);
            Perceive(mind, observation);
            Decay(mind);
            if (!onDuty) cognitionTree.Tick(new(mind, observation));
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

    public AgentIntent GetIntent(int id)
    {
        var mind = GetMind(id);
        return mind.Intent with { CommitmentUntil = mind.IntentUntil, CarriedItem = Carrying(mind) };
    }
    internal AgentIntent GetCurrentIntent(int id)
    {
        var mind = GetMind(id);
        return mind.IntentUntil == mind.Intent.CommitmentUntil
            ? mind.Intent : mind.Intent with { CommitmentUntil = mind.IntentUntil };
    }
    internal string GetCarriedItem(int id) => Carrying(GetMind(id));
    public IReadOnlyList<ScheduleEntry> GetSchedule(int id) => GetMind(id).Schedule.AsReadOnly();
    public double GetPerceptionRange(int id)
    {
        GetMind(id);
        return observations.TryGetValue(id, out var o) && o.Active && !o.Inside && o.VehicleId is null ? 8 : 0;
    }
    public IReadOnlyList<ChoiceEstimate> EvaluateChoices(int residentId)
    {
        var m = GetMind(residentId);
        var o = ObservationOf(residentId) ?? new(residentId, m.Identity.Home.X, m.Identity.Home.Z, true, false, false, null, "unknown");
        return Evaluate(m, o).AsReadOnly();
    }

    // A host may communicate a player-requested errand, but cannot bypass eligibility, commitments or navigation.
    public bool RequestActivity(int residentId, string affordanceId, bool urgent = false)
    {
        var m = GetMind(residentId);
        if (!byAffordance.TryGetValue(affordanceId, out var a) || !Eligible(m, a)) return false;
        if (!urgent && (m.Partner is not null || m.Goal is not null && now < m.CommitmentUntil)) return false;
        Interrupt(m, urgent ? "Urgent host request interrupted the prior commitment." : "Accepted a requested errand.", false);
        m.Discovered.Add(a.Id);
        return StartGoal(m, a, "Accepted requested errand; physical prerequisites still apply.");
    }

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

    public bool OfferConversation(int initiatorId, int recipientId)
    {
        var a = GetMind(initiatorId);
        var b = GetMind(recipientId);
        if (Inspecting?.Invoke(initiatorId) == true || Inspecting?.Invoke(recipientId) == true || a.OnDuty || b.OnDuty || initiatorId == recipientId || !observations.TryGetValue(initiatorId, out var oa) ||
            !observations.TryGetValue(recipientId, out var ob) || !oa.Active || !ob.Active ||
            oa.Inside || ob.Inside || oa.VehicleId is not null || ob.VehicleId is not null ||
            Distance(oa.X, oa.Z, ob.X, ob.Z) > 3 || a.Partner is not null || b.Partner is not null ||
            a.Goal is not null && now < a.CommitmentUntil || b.Goal is not null && now < b.CommitmentUntil ||
            a.Cooldowns.GetValueOrDefault(recipientId) > now || b.Cooldowns.GetValueOrDefault(initiatorId) > now) return false;
        var ap = DecisionPolicy.SocialAcceptanceCore(a.Identity.Personality, in a.Needs, in a.Emotion, a.Relationships.GetValueOrDefault(recipientId)?.Trust ?? .1, sociability);
        var bp = DecisionPolicy.SocialAcceptanceCore(b.Identity.Personality, in b.Needs, in b.Emotion, b.Relationships.GetValueOrDefault(initiatorId)?.Trust ?? .1, sociability);
        if (a.Random.Next() > ap || b.Random.Next() > bp)
        {
            a.Cooldowns[recipientId] = b.Cooldowns[initiatorId] = now + 6;
            Remember(a, "social", $"Invitation to {b.Identity.Name} was declined.", recipientId, null, .2);
            if (expanded) ConsiderGrievance(a, b);
            return false;
        }
        Interrupt(a, "Mutually accepted conversation.", false);
        Interrupt(b, "Mutually accepted conversation.", false);
        var until = now + Duration(a, 9 + 8 * b.Identity.Personality.Patience);
        a.Partner = recipientId;
        b.Partner = initiatorId;
        a.CommitmentUntil = b.CommitmentUntil = until;
        a.Stage = b.Stage = "Greeting";
        var familiarA = a.Relationships.GetValueOrDefault(recipientId)?.Conversations > 0;
        var familiarB = b.Relationships.GetValueOrDefault(initiatorId)?.Conversations > 0;
        a.GreetingUntil = b.GreetingUntil = now + (familiarA && familiarB ? 1.2 : 1.8);
        var acceptance = $"Both accepted (p={ap:F2}, {bp:F2}); holding a reciprocal commitment. ";
        a.Reason = acceptance + (familiarA ? $"Recognizes {b.Identity.Name} from prior meetings." : $"Introduces themself to {b.Identity.Name}.");
        b.Reason = acceptance + (familiarB ? $"Recognizes {a.Identity.Name} from prior meetings." : $"Introduces themself to {a.Identity.Name}.");
        a.Intent = SocialIntent(a, oa);
        b.Intent = SocialIntent(b, ob);
        Remember(a, "greeting", a.Reason, recipientId, null, .55);
        Remember(b, "greeting", b.Reason, initiatorId, null, .55);
        conversationCount++;
        return true;
    }

    public TownEvent NotifyEvent(string kind, string title, double x, double z, double duration = 60, int? targetId = null)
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
            Started = now, Expires = kind == "rain" && targetId == -1 ? double.MaxValue : now + duration, TargetId = targetId
        };
        RegisterEvent(e);
        return e;
    }

    public void NotifyVehicleRepaired(int vehicleId)
    {
        foreach (var e in events.Where(e => e.Kind == "breakdown" && e.TargetId == vehicleId && !e.Resolved))
            Resolve(e, "Host confirmed physical vehicle repair.");
    }

    public InspectorReport Inspect(int residentId, bool detailed = true)
    {
        var m = GetMind(residentId);
        var story = new InspectorReport($"person-{residentId}", m.Identity.Name, m.Identity.Occupation, m.Intent.Activity,
            m.Reason, [], m.Goal?.Name ?? (m.OnDuty && m.Intent.AffordanceId is { } site ? byAffordance.GetValueOrDefault(site)?.Name : null),
            RecentMemories(m), StoryReason(m));
        if (!detailed) return story;
        var p = m.Identity.Personality;
        var choices = m.Choices.Count > 0 ? m.Choices : EvaluateChoices(residentId);
        var currentAffordance = m.Goal ?? (m.Intent.AffordanceId is not null ? byAffordance.GetValueOrDefault(m.Intent.AffordanceId) : null);
        InspectorRow[] personality =
        [
            Row("Openness", p.Openness), Row("Conscientiousness", p.Conscientiousness), Row("Extraversion", p.Extraversion),
            Row("Agreeableness", p.Agreeableness), Row("Neuroticism", p.Neuroticism), Row("Patience", p.Patience),
            Row("Curiosity", p.Curiosity), Row("Punctuality", p.Punctuality), Row("Generosity", p.Generosity),
            Row("Risk tolerance", p.RiskTolerance), Row("Habit", p.Habit)
        ];
        return story with { Sections =
        [
            new("Identity", [new("Home", m.Identity.Home.Name), new("Workplace", m.Identity.Workplace.Name),
                new("Render role (not a policy)", m.Identity.Role),
                new("Vehicle", expanded && m.Identity.VehicleId == TownSimulation.Wagon ? "None" : m.Identity.VehicleId?.ToString(CultureInfo.InvariantCulture) ?? "None")]),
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
            new("Utility and softmax", choices.Select(c => new InspectorRow(c.Activity + " · " + c.AffordanceId,
                $"u={c.Utility:F3}; p={c.Probability:P1}; {c.Reason}", c.Probability)).ToArray()),
            new("Hierarchical BT and GOAP", [new("Root", "Reactive selector: emergency > reciprocal social > committed sequence > utility > idle"),
                new("Leaf", m.Stage), new("Goal", m.Goal?.Id ?? "None"), new("Commitment until", F(m.CommitmentUntil)),
                new("Tools", m.HasTools.ToString()), .. m.Plan.Select((a, i) => new InspectorRow($"{(i == m.PlanIndex ? "▶" : "·")} {a.Name}",
                    $"{a.AffordanceId}; requires {a.Preconditions}; effects {a.Effects}"))]),
            new("Relationships", m.Relationships.Values.OrderByDescending(r => r.Affinity).Select(r =>
                new InspectorRow(residents[r.OtherId].Name, $"trust {r.Trust:F2}; affinity {r.Affinity:F2}; meetings {r.Conversations}", r.Trust)).ToArray()),
            new("Memory", m.Memories.AsEnumerable().Reverse().Select(e => new InspectorRow($"{e.At:F1} · {e.Kind}", e.Text, e.Salience)).ToArray()),
            new("Remembered decisions", m.Memories.AsEnumerable().Reverse().Where(e => e.Decision is not null).Select(e =>
                new InspectorRow($"{e.At:F1} · {e.Decision!.SelectedAffordanceId}",
                    $"u={e.Decision.Utility:F3}; p={e.Decision.Probability:P1}; {e.Decision.Reason}; candidates: " +
                    string.Join("; ", e.Decision.Candidates.Select(c => $"{c.AffordanceId} u={c.Utility:F3} p={c.Probability:P1} {c.Reason}")),
                    e.Decision.Probability)).ToArray()),
            new("Information", m.Information.Values.Select(i => new InspectorRow(i.EventId,
                $"source {i.SourceId?.ToString() ?? "witness"}; confidence {i.Confidence:F2}; learned {i.Learned:F1}", i.Confidence)).ToArray()),
            new("Destination and perception", [new("Stand position", $"{m.Intent.DestinationX:F2}, {m.Intent.DestinationZ:F2}"),
                new("Travel", m.Intent.Travelling.ToString()), new("Physical observation", ObservationOf(residentId)?.MotionState ?? "Absent"),
                new("Discovered affordances", m.Discovered.Count.ToString(CultureInfo.InvariantCulture)), new("Reasoning", m.Reason)])
        ] };
    }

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
        if (m.Schedule.Any(s => s.Activity == goal.Activity && InHours(hour, s.StartHour, s.EndHour)))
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

    // The story card only needs a few human-readable moments. Keep raw reasoning in the inspector.
    private string[] RecentMemories(Mind m)
    {
        var recent = new List<string>(3);
        for (var i = m.Memories.Count - 1; i >= 0 && recent.Count < 3; i--)
        {
            var entry = m.Memories[i];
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
                    foreach (var i in m.Information.Values.Where(i => i.SourceId is not null))
                        links.Add(new(i.SourceId!.Value, m.Identity.Id, i.Confidence, i.EventId));
                break;
            default: throw new ArgumentException("Debug modes: social, perception, occupancy, intent, events, propagation.", nameof(mode));
        }
        return new(mode, points, links, ["Coordinates are safe actor stands; navigation and traffic overlays belong to the physical host."]);
    }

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
        AddPublic("home-0", "The Anderson home", "shelter", 28.12, -10, 8, 15, 0, 24, true, "porch shelter", new(Safety: -.5));
        AddPublic("home-1", "The Bennett home", "shelter", 28.12, 10, 8, 15, 0, 24, true, "porch shelter", new(Safety: -.5));
        AddPublic("home-2", "The Wilson home", "shelter", 33, -28.12, 8, 15, 0, 24, true, "porch shelter", new(Safety: -.5));
        AddPublic("fountain", "Founders’ Fountain", "explore", 5, 4, 8, 14, 0, 24, false, "watch the fountain", new(Stimulation: -.3));
        AddPublic("clock", "Maplewood Clock Tower", "explore", -7, -9, 6, 10, 0, 24, false, "watch the clock", new(Stimulation: -.25));
        AddPublic("gazebo", "Saturday Bandstand", "socialize", 12, -9, 8, 22, 0, 24, false, "bandstand company", new(Social: -.4));
        AddPublic("newsstand", "Corner Newsstand", "read", -12, 26.8, 3, 9, 6, 19, false, "daily news", new(Stimulation: -.3));
        (double X, double Z)[] benches = [(-6, 5.75), (7, 6.75), (7, -6.75), (-8, 10.75), (10.75, 2), (-10.75, 2)];
        for (var i = 0; i < benches.Length; i++) AddPublic("bench-" + i, "Park bench " + (i + 1), "rest", benches[i].X, benches[i].Z, 2, 16, 0, 24, false, "park rest", new(Fatigue: -.35));
        (double X, double Z)[] mailboxes = [(25.7, -8), (25.7, 12), (25.7, -31), (expanded ? -8.2 : -12, -27.1), (12, 37.8), (expanded ? -27.9 : -25.5, 12)];
        for (var i = 0; i < mailboxes.Length; i++) AddPublic("mailbox-" + i, "Three-cent letter " + (i + 1), "deliver", mailboxes[i].X, mailboxes[i].Z + .95, 1, 5, 6, 20, false, "letter delivered; purpose");
    }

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

    private SemanticAffordance Add(string id, string name, string place, string activity, double x, double z, int capacity,
        double duration, double opens, double closes, bool indoor, int? owner, string preconditions, string effects, string? eventId = null,
        NeedDelta? needDeltas = null)
    {
        var deltas = needDeltas ?? DefaultNeedDeltas(activity);
        var a = new SemanticAffordance { Id = id, Name = name, PlaceId = place, Activity = activity, X = x, Z = z,
            Capacity = capacity, Duration = duration, Opens = opens, Closes = closes, Indoor = indoor, ResidentId = owner,
            Preconditions = preconditions, Effects = effects + "; " + FormatNeedDeltas(deltas), EventId = eventId,
            NeedDeltas = deltas, UsesActivityDefaultEffects = needDeltas is null };
        affordances.Add(a);
        byAffordance.Add(a.Id, a);
        return a;
    }

    // Perception still walks the original event list in order. Direct lookups
    // during availability checks and memory decay use the same objects by ID.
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
        if (e.Kind is "fight" or "arrest" || e.Kind == "breakdown" && FaultPriority != null ||
            e.Kind == "gathering" && InviteGathering != null) response.Enabled = false;
        response.Available = response.Enabled && !e.Resolved;
        publicAffordances.Add(response);
    }

    private TownEvent? FindIncident(string id) => eventsById.GetValueOrDefault(id);

    // A resident can resolve an incident before the next resident decides.
    // Invalidate on each event change, including imports and paused weather
    // edits. Track the latest expiry so overlapping showers remain independent.
    private (int Active, double? RainUntil) EventSummary => eventSummary ??= SummarizeEvents();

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
            a.Available = a.Enabled && InHours(hour, a.Opens, a.Closes) && (!rain || !NeedsDryWeather(a.Id)) &&
                (a.Id != "platform" || AtPlatform) &&
                (a.EventId is null || incident is { Resolved: false });
        }
    }

    // The school planner owns all 24 desks. Ordinary work goals share the
    // two teaching stations, including time in the aisle on the way out.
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

    private bool Eligible(Mind m, SemanticAffordance a) => a.Available &&
        !(expanded && a.Activity == "work" && m.Identity.Role == "officer") &&
        InHours(hour, a.Opens, a.Closes) && (a.ResidentId is null || a.ResidentId == m.Identity.Id) &&
        (a.PlaceId != "school" || TeachingStationFree(m, a)) &&
        (a.Id is not ("play" or "catch" or "hopscotch") || m.Identity.Appearance?.Category == "child") &&
        (a.Id != "platform" || AtPlatform) &&
        (a.Activity != "deliver" || m.Identity.Role == "postal") &&
        (a.Activity != "assist" || (!expanded || m.Identity.Appearance?.Category != "child") &&
            (m.HasTools || byAffordance["hardware"].Available)) &&
        (a.EventId is null || m.Information.ContainsKey(a.EventId)) &&
        (a.Slots.Count < a.Capacity || a.Slots.Exists(m.OwnsSlot));

    private BehaviorStatus ProtectGoal(CognitionContext context)
    {
        var m = context.Mind;
        if (now < m.CommitmentUntil || m.Slot is not null || expanded && m.Goal?.Activity == "assist") return BehaviorStatus.Running;
        m.Choices = Evaluate(m, context.Observation);
        var current = m.Choices.FirstOrDefault(c => c.AffordanceId == m.Goal!.Id)?.Utility ?? double.NegativeInfinity;
        if (m.Choices.Count == 0 || m.Choices.Max(c => c.Utility) <= current + 1.4) return BehaviorStatus.Running;
        Interrupt(m, "Commitment elapsed and a materially stronger need warrants replanning.", true);
        return BehaviorStatus.Failure;
    }

    private List<ChoiceEstimate> Evaluate(Mind m, AgentSample o)
    {
        var choices = new List<ChoiceEstimate>();
        var raining = EffectiveRain;
        // Choose maps one seeded draw onto the cumulative probabilities below.
        // Sorting by site id keeps that mapping stable after a save and reload.
        foreach (var id in m.Discovered.Ordered)
        {
            if (!byAffordance.TryGetValue(id, out var a) || !Eligible(m, a)) continue;
            var distance = Distance(o.X, o.Z, a.X, a.Z);
            // Score each candidate without capturing it in two new predicates.
            // Familiarity saturates at eight visits, so older matches add nothing.
            var schedule = 0d;
            foreach (var entry in m.Schedule)
                if (entry.Activity == a.Activity && InHours(hour, entry.StartHour, entry.EndHour))
                    schedule += entry.Importance;
            var visits = 0;
            foreach (var memory in m.Memories)
                if (memory.Kind == "activity" && memory.Text.Contains(a.Id, StringComparison.Ordinal) && ++visits == 8)
                    break;
            var utility = DecisionPolicy.UtilityCore(m.Identity.Personality, in m.Needs, a.Activity, distance,
                m.Preferences.GetValueOrDefault(a.Activity), schedule, raining, visits / 8d, sociability);
            if (raining && !a.Indoor) utility -= .8 * (1 + m.Identity.Personality.Neuroticism);
            if (a.Activity == "assist") utility += 1.2;
            if (expanded) utility += ActivityUtility(m, a, distance, raining);
            choices.Add(new(a.Id, a.Activity, utility, 0, $"distance {distance:F1}; schedule {schedule:F2}; learned {m.Discovered.Contains(a.Id)}"));
        }
        // Decisions run serially within one world. Reuse the numeric work space
        // and copy each probability into its own immutable choice before it can
        // be kept by the inspector or a resident's decision history.
        if (choices.Count > choiceWeights.Length) choiceWeights = new double[choices.Count * 2];
        var weights = choiceWeights.AsSpan(0, choices.Count);
        for (var i = 0; i < choices.Count; i++) weights[i] = choices[i].Utility;
        DecisionPolicy.SoftmaxInPlace(weights, .12 + .75 * randomness);
        for (var i = 0; i < choices.Count; i++) choices[i] = choices[i] with { Probability = weights[i] };
        return choices;
    }

    private void Choose(Mind m, AgentSample o)
    {
        m.Choices = Evaluate(m, o);
        if (m.Choices.Count == 0) { m.Reason = "No discovered, open, compatible, unreserved affordance."; return; }
        var sample = m.Random.Next();
        var choice = m.Choices[^1];
        foreach (var c in m.Choices) { sample -= c.Probability; if (sample <= 0) { choice = c; break; } }
        if (StartGoal(m, byAffordance[choice.AffordanceId],
            $"Softmax selected {choice.Activity} (utility {choice.Utility:F2}, probability {choice.Probability:P1}); needs, traits, schedule and travel cost contributed."))
        {
            var candidates = m.Choices.OrderByDescending(c => c.Probability).Take(12).ToList();
            if (candidates.All(c => c.AffordanceId != choice.AffordanceId)) candidates[^1] = choice;
            while (m.Memories.Count(e => e.Kind == "decision") >= 16)
                m.Memories.RemoveAt(m.Memories.FindIndex(e => e.Kind == "decision"));
            Remember(m, "decision", m.Reason, null, m.Goal?.EventId, .7,
                new(choice.AffordanceId, choice.Activity, choice.Utility, choice.Probability,
                    $"{m.Reason} {choice.Reason}", candidates.AsReadOnly()));
        }
    }

    private bool StartGoal(Mind m, SemanticAffordance a, string reason)
    {
        if (!Eligible(m, a)) return false;
        var plan = GoapPlanner.Plan(a, byAffordance["hardware"], m.HasTools, out var expanded);
        plannerExpansions += expanded;
        if (plan.Count == 0 || plan.Any(p => !byAffordance[p.AffordanceId].Available)) return false;
        Reserve(m, a, now + 120);
        m.Goal = a;
        m.HasRidden = false;
        m.RideMoved = false;
        m.Plan = plan;
        m.PlanIndex = 0;
        m.Stage = "Navigate";
        m.PerformUntil = 0;
        m.GoalStarted = now;
        m.CommitmentUntil = now + 6 + 12 * m.Identity.Personality.Conscientiousness + 8 * m.Identity.Personality.Patience;
        m.Reason = reason;
        if (observations.TryGetValue(m.Identity.Id, out var observation)) Execute(m, observation);
        return true;
    }

    private void LeaveUnavailableGoal(Mind m, string site, AgentSample? o)
    {
        var shelter = site switch
        {
            "cafe" => "diner",
            "hall" or "play" or "catch" or "hopscotch" => "library",
            _ => null
        };
        Interrupt(m, "This stop is no longer available. Deciding where to go next.", false);
        m.Intent = Idle(m, o);
        if (shelter is not null && byAffordance[shelter] is { Available: true } indoors && Eligible(m, indoors))
        {
            m.Discovered.Add(shelter);
            StartGoal(m, indoors, "Moving indoors after the outdoor activity closed.");
        }
    }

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
                    Remember(m, "social", $"Talking with {counterpart.Identity.Name} after greeting.", partner, null, .65);
                    Remember(counterpart, "social", $"Talking with {m.Identity.Name} after greeting.", m.Identity.Id, null, .65);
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
        if (!m.Goal.Available || now - m.GoalStarted > 240)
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
            if (!Eligible(m, m.Goal)) { Interrupt(m, "Reservation lost; retry utility selection.", false); return; }
            Reserve(m, m.Goal, now + 30);
        }
        else m.Goal.Slots[ownReservation] = new(m.Identity.Id, now + 30);
        if (m.PlanIndex >= m.Plan.Count) { Finish(m); return; }
        var action = m.Plan[m.PlanIndex];
        var target = byAffordance[action.AffordanceId];
        if (!target.Available)
        {
            Interrupt(m, "GOAP prerequisite location closed.", false);
            return;
        }
        if (action.Name.StartsWith("Navigate", StringComparison.Ordinal))
        {
            if (Navigate(m, o, target)) { m.PlanIndex++; m.Stage = "Ready"; m.PerformStarted = now; }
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
            if (m.Stage != "Acquire") { m.Stage = "Acquire"; m.PerformUntil = now + Duration(m, 4); }
            m.Intent = Intent(m, target, false, true, false, null, "shopping");
            if (now >= m.PerformUntil)
            {
                m.HasTools = true;
                target.Slots.RemoveAll(m.OwnsSlot);
                m.PlanIndex++;
                m.Stage = "Navigate";
                Remember(m, "plan", "Acquired tools after physically reaching the supply shop.", null, null, .6);
            }
            return;
        }
        if (target.Id is "catch" or "hopscotch")
        {
            if (m.Stage == "Perform" || !Navigate(m, o, target)) return;
            if (m.Stage != "Ready") { m.Stage = "Ready"; m.PerformStarted = now; }
            if (now - m.PerformStarted > 45) Interrupt(m, "No playmate arrived in time.", false);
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
            var duration = m.SlotGesture switch
            {
                "slide" => Math.Clamp(Duration(m, 8), 6, 12),
                "swing" => Math.Clamp(Duration(m, 13), 9, 17),
                _ => Duration(m, target.Duration)
            };
            m.PerformUntil = now + duration;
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
            !vehicle.Active || vehicle.Broken || vehicle.OwnerId != m.Identity.Id || expanded && vehicleId == TownSimulation.Wagon ||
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

    private void Finish(Mind m)
    {
        if (m.Goal is null) return;
        var purchasedPaper = expanded && m.Goal.Id == "newsstand" && !EffectiveRain;
        Remember(m, "activity", $"Completed {m.Goal.Activity} at {m.Goal.Id}; observed arrival and duration elapsed.", null, m.Goal.EventId, .6);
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

    private static void Satisfy(Mind m, NeedDelta d)
    {
        var n = m.Needs;
        m.Needs = new(Clamp(n.Hunger + d.Hunger), Clamp(n.Fatigue + d.Fatigue), Clamp(n.Social + d.Social),
            Clamp(n.Stimulation + d.Stimulation), Clamp(n.Safety + d.Safety), Clamp(n.WorkObligation + d.WorkObligation),
            Clamp(n.Comfort + d.Comfort));
        m.Emotion = m.Emotion with { Valence = Math.Clamp(m.Emotion.Valence + .15, -1, 1), Stress = Clamp(m.Emotion.Stress - .12) };
    }

    private void ApplyEffects(Mind m, SemanticAffordance a)
    {
        var d = a.NeedDeltas;
        if (m.SlotGesture == "eating")
        {
            d = d with { Hunger = a.Id == "cafe" ? -.6 : -.35 };
            if (a.Id != "cafe") { m.CarriedItem = ""; m.CarryUntil = now; }
        }
        else if (m.SlotGesture == "drinking") d = d with { Comfort = -.3 };
        else if (m.SlotGesture == "reading") d = d with { Stimulation = -.4 };
        else if (m.SlotGesture == "sitting" && m.Intent.Gesture == "talking") d = d with { Social = -.2 };
        Satisfy(m, d);
        var carried = a.Id switch
        {
            "market" or "cooperative" => "shopping-bag",
            "newsstand" => "newspaper", "bakery" => "bread", "library" or "books" => "book", _ => ""
        };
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
                UpdateRelationship(minds[v.OwnerId], m, .2);
                Remember(minds[v.OwnerId], "help", $"{m.Identity.Name} repaired my vehicle; host may now clear Broken.", m.Identity.Id, e.Id, .9);
            }
        }
    }

    // Every resident reaches this code 20 times per simulated second. Needs
    // and emotions live directly on the mind as values, so updating both here
    // avoids creating two short-lived objects per resident on every tick.
    private void UpdateNeeds(Mind m, in AgentSample observed, double dt, int crowdCount, bool raining, double blend)
    {
        var p = m.Identity.Personality;
        var n = m.Needs;
        // A missing observation supplies false for both Inside and Active.
        var sheltered = observed.Inside;
        var crowding = observed is { Active: true, Inside: false } ? crowdCount / 9d : 0;
        var workingHours = false;
        foreach (var entry in m.Schedule)
            if (entry.Activity == "work" && InHours(hour, entry.StartHour, entry.EndHour)) { workingHours = true; break; }
        var atHome = sheltered && m.OnDuty && m.Intent.Activity == "evening" && m.Intent.Inside;
        var sleeping = atHome && m.Intent.Gesture == "sleeping";
        var meal = atHome && !sleeping && m.Intent.Gesture is "relaxing" or "waking";
        m.Needs = new(Clamp(n.Hunger + dt * (meal ? -.006 : .0013)), Clamp(n.Fatigue + dt * (sleeping ? -.007 : .00085)),
            Clamp(n.Social + dt * (.0005 + p.Extraversion * .001)), Clamp(n.Stimulation + dt * (.0005 + p.Curiosity * .0011)),
            Clamp(n.Safety + dt * (raining && !sheltered ? .003 : -.001)),
            Clamp(n.WorkObligation + dt * (workingHours
                ? .0012 + .0008 * p.Conscientiousness : -.0003)),
            Clamp(n.Comfort + dt * (sheltered ? -.0025 : raining ? .004 : .0015 * crowding - .0004)));
        // Emotion responds to this tick's updated needs. Using the previous values shifts later decisions.
        var pressure = (m.Needs.Hunger + m.Needs.Fatigue + m.Needs.Safety + m.Needs.Comfort + m.Needs.WorkObligation * .5) / 4.5;
        m.Emotion = new(Math.Clamp(m.Emotion.Valence + ((.4 - pressure) - m.Emotion.Valence) * blend, -1, 1),
            Clamp(m.Emotion.Arousal + (pressure - m.Emotion.Arousal) * blend),
            Clamp(m.Emotion.Stress + (pressure * (.3 + .7 * p.Neuroticism) - m.Emotion.Stress) * blend));
    }

    private void Perceive(Mind m, AgentSample o)
    {
        foreach (var a in publicAffordances)
            if (Distance(o.X, o.Z, a.X, a.Z) <= 18 && a.EventId is null) m.Discovered.Add(a.Id);
        foreach (var e in events)
            if (!e.Resolved && (e.Kind is "rain" or "train" || Distance(o.X, o.Z, e.X, e.Z) <= 18))
                Learn(m, e, null, 1);
        foreach (var other in spatial.Nearby(o.X, o.Z, 8))
        {
            perceptionCandidates++;
            if (other.Id == o.Id) continue;
            if (m.Stage == "Conversation" && m.Partner == other.Id) Share(minds[other.Id], m);
        }
    }

    private bool TrySocial(Mind m, AgentSample o)
    {
        if (o.Inside || o.Moving || o.VehicleId is not null || m.Needs.Social < .35 || sociability == 0) return false;
        foreach (var other in spatial.Nearby(o.X, o.Z, 3).Where(n => n.Id != o.Id).OrderBy(n => n.Id))
            if (OfferConversation(o.Id, other.Id)) return true;
        return false;
    }

    private bool TryEmergency(Mind m, AgentSample o)
    {
        // A witness with tools can go straight to the motor. Give them a chance to
        // volunteer before the response slots fill with long trips to the supply shop.
        if (expanded && m.HasTools && m.Goal?.Activity != "assist" && m.Partner is null && !o.Inside &&
            o.VehicleId is null && m.Identity.Appearance?.Category != "child")
        {
            foreach (var incident in events)
            {
                if (incident.Kind != "breakdown" || incident.Resolved || !m.Information.ContainsKey(incident.Id)) continue;
                var repair = byAffordance["respond-" + incident.Id];
                if (Distance(o.X, o.Z, repair.X, repair.Z) > 18 || !Eligible(m, repair)) continue;
                Interrupt(m, "A stalled motor nearby needs the tools I carry.", true);
                return StartGoal(m, repair, "Heard about a nearby breakdown and already have the tools to help.");
            }
        }
        // Scan in event order and stop at the first known emergency in range.
        // This preserves which call gets priority and avoids a predicate per resident.
        TownEvent? emergency = null;
        foreach (var e in events)
        {
            if (e.Resolved || e.Kind != "emergency" || !m.Information.ContainsKey(e.Id) ||
                Distance(o.X, o.Z, e.X, e.Z) >= 22) continue;
            emergency = e;
            break;
        }
        if (emergency is null || m.Goal?.EventId == emergency.Id || m.Identity.Personality.Generosity + m.Identity.Personality.RiskTolerance < .6) return false;
        var goal = byAffordance["respond-" + emergency.Id];
        if (!Eligible(m, goal) || !m.HasTools && !byAffordance["hardware"].Available) return false;
        Interrupt(m, "Emergency reactive BT branch preempted the commitment.", true);
        return StartGoal(m, goal, "Emergency: helping outweighs the current commitment; planning prerequisites before assistance.");
    }

    private void Share(Mind source, Mind recipient)
    {
        // Resolved news remains in memory but must not displace active stories.
        var shared = 0;
        foreach (var i in source.Information.Values.OrderByDescending(i => i.Confidence))
        {
            if (FindIncident(i.EventId) is not { Resolved: false } e) continue;
            Learn(recipient, e, source.Identity.Id, i.Confidence * .9);
            if (++shared == 3) break;
        }
    }

    private void Learn(Mind m, TownEvent e, int? source, double confidence)
    {
        if (m.Information.TryGetValue(e.Id, out var existing) && existing.Confidence >= confidence) return;
        if (existing is null) e.KnownBy++;
        m.Information[e.Id] = new(e.Id, now, source, confidence);
        if (m.Information.Count > 32) Forget(m, m.Information.Values.MinBy(i => i.Learned)!.EventId);
        m.Discovered.Add("respond-" + e.Id);
        Remember(m, "information", source is null ? $"Witnessed {e.Title}." : $"{residents[source.Value].Name} told me: {e.Title}.", source, e.Id, confidence * .8);
    }

    private void CompleteConversation(Mind a, Mind b)
    {
        Share(a, b);
        Share(b, a);
        UpdateRelationship(a, b, .08);
        UpdateRelationship(b, a, .08);
        foreach (var m in new[] { a, b })
        {
            m.Needs = m.Needs with { Social = Clamp(m.Needs.Social - .4) };
            m.Emotion = m.Emotion with { Valence = Math.Clamp(m.Emotion.Valence + .2, -1, 1) };
            m.Cooldowns[m.Partner!.Value] = now + 25 + 35 * m.Identity.Personality.Habit;
            Remember(m, "social", $"Conversation completed with {residents[m.Partner.Value].Name}; trust strengthened.", m.Partner, null, .7);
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

    private void UpdateRelationship(Mind a, Mind b, double amount, bool conversation = true)
    {
        if (a.Identity.Id == b.Identity.Id) return;
        var old = a.Relationships.GetValueOrDefault(b.Identity.Id) ?? new(b.Identity.Id, .15, .1, 0, now);
        a.Relationships[b.Identity.Id] = old with { Trust = Clamp(old.Trust + amount), Affinity = Clamp(old.Affinity + amount),
            Conversations = old.Conversations + (conversation ? 1 : 0), LastMet = now };
        while (a.Relationships.Count > 32) a.Relationships.Remove(a.Relationships.Values.MinBy(r => r.Trust + r.LastMet / Math.Max(1, now))!.OtherId);
    }

    private void Interrupt(Mind m, string reason, bool memory)
    {
        if (m.Partner is int partner)
        {
            var other = minds[partner];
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
            Remember(m, "interruption", reason, null, m.Goal?.EventId, .8);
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

    private void Remember(Mind m, string kind, string text, int? other, string? eventId, double salience, DecisionMemory? decision = null)
    {
        m.Memories.Add(new(now, kind, text, other, eventId, Clamp(salience), decision));
        if (m.Memories.Count > 64) m.Memories.RemoveAt(0);
    }

    private void Forget(Mind m, string id)
    {
        if (m.Information.Remove(id) && FindIncident(id) is { } incident)
            incident.KnownBy--;
    }

    private void Decay(Mind m)
    {
        var delta = Math.Max(0, now - m.LastDecay);
        m.LastDecay = now;
        var retention = Math.Exp(-delta / 600);
        for (var i = 0; i < m.Memories.Count; i++)
            m.Memories[i] = m.Memories[i] with { Salience = m.Memories[i].Salience * retention };
        m.Memories.RemoveAll(e => now - e.At > 1800 || e.Salience * Math.Exp(-(now - e.At) / 600) < .04);
        // All relationships use this resident's elapsed time. Only the memory
        // cutoff above depends on each individual episode's age. Reuse key
        // storage so removals preserve dictionary order without fresh arrays.
        var amount = m.Relationships.Count == 0 ? 1 : Math.Exp(-delta / 7200);
        decayIds.Clear();
        decayIds.AddRange(m.Relationships.Keys);
        foreach (var id in decayIds)
        {
            var r = m.Relationships[id];
            m.Relationships[id] = r with { Trust = r.Trust * amount, Affinity = r.Affinity * amount };
            if (now - r.LastMet > 14400) m.Relationships.Remove(id);
        }
        while (m.Relationships.Count > 32) m.Relationships.Remove(m.Relationships.Values.MinBy(r => r.Trust + r.LastMet / Math.Max(1, now))!.OtherId);
        informationIds.Clear();
        informationIds.AddRange(m.Information.Keys);
        foreach (var id in informationIds)
            if (now - m.Information[id].Learned > 1200 || FindIncident(id) is null) { Forget(m, id); m.Discovered.Remove("respond-" + id); }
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
        var platformArrival = AtPlatform && PhysicalTrainSchedule.Sample(previousElapsed).State != PhysicalTrainSchedule.Phase.AtPlatform;
        if (platformArrival && EventSummary.Active < 16)
        {
            trainUntil = PlatformDeparture();
            NotifyEvent("train", QuietHours ? "The night mail from Chicago" : "The Chicago train brings mail and returning families",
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
                if (v.OwnerId >= 0 && v.OwnerId < minds.Length) Learn(minds[v.OwnerId], e, null, 1);
                if (eventFrequency > 0 && random.Next() < .2 && EventSummary.Active < 16)
                    NotifyEvent("emergency", "A leaking motor needs urgent attention", v.X, v.Z, 180, v.Id);
            }
        }
        UpdateTrafficQueue(dt);
        if (eventFrequency > 0 && dt > 0 && EventSummary.Active < 8 && random.Next() < RandomEventChance(dt, eventFrequency))
        {
            var a = publicAffordances[randomIndex(publicAffordances.Count)];
            var hazard = random.Next();
            // Weather changes only through the controls. Preserve the old
            // breakdown probability and share the remaining daytime starts
            // between calls for help and gatherings.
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
                    if (v.OwnerId >= 0 && v.OwnerId < minds.Length) Learn(minds[v.OwnerId], e, null, 1);
                    if (random.Next() < .3 && FaultPriority == null && EventSummary.Active < 16)
                        NotifyEvent("emergency", "Smoke from a stalled engine needs immediate attention", v.X, v.Z, 180, v.Id);
                }
                else if (!QuietHours) ProposeGathering("Neighbors stop to catch up", a.X, a.Z);
            }
            else if (QuietHours) return;
            else if (hazard < .66)
                NotifyEvent("emergency", "A neighbor calls for help with fallen cargo", a.X, a.Z, 180);
            else ProposeGathering("Neighbors swap stories", a.X, a.Z);
        }
    }

    // An average half hour of town time at 1×, independent of the step size.
    internal static double RandomEventChance(double dt, double frequency) =>
        1 - Math.Exp(-dt * frequency * TownSimulation.TownHoursPerSecond / .5);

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
    private void RetireEvent(TownEvent e)
    {
        events.Remove(e);
        eventsById.Remove(e.Id);
        eventSummary = null;
        if (byAffordance.Remove("respond-" + e.Id, out var a)) { affordances.Remove(a); publicAffordances.Remove(a); }
        foreach (var m in minds)
        {
            m.Information.Remove(e.Id);
            m.Discovered.Remove("respond-" + e.Id);
            if (m.Goal?.EventId == e.Id) Interrupt(m, "Resolved incident retired from the bounded event registry.", false);
        }
    }
    private void Resolve(TownEvent e, string resolution)
    {
        e.Resolved = true;
        eventSummary = null;
        e.Resolution = resolution;
        if (byAffordance.TryGetValue("respond-" + e.Id, out var a)) { a.Available = false; a.Slots.Clear(); }
    }

    private double Duration(Mind m, double baseline)
    {
        // Lognormal dwell, with trait-scaled mean: duration depends on activity/state, not a periodic role phase.
        var u = Math.Max(1e-12, m.Random.Next());
        var normal = Math.Sqrt(-2 * Math.Log(u)) * Math.Cos(2 * Math.PI * m.Random.Next());
        return Math.Clamp(baseline * (.7 + .6 * m.Identity.Personality.Patience) * Math.Exp(normal * .3 - .045), 3, 180);
    }

    private AgentIntent Intent(Mind m, SemanticAffordance target, bool travelling, bool inside, bool vehicle, int? vehicleId, string gesture)
    {
        var progress = m.Stage == "Perform" ? Clamp((now - m.PerformStarted) / Math.Max(.001, m.PerformUntil - m.PerformStarted)) : 0;
        int? mailbox = target.Activity == "deliver" && target.Id.StartsWith("mailbox-", StringComparison.Ordinal) &&
            int.TryParse(target.Id.AsSpan(8), out var index) && index is >= 0 and < 6 ? index : null;
        if (gesture == "delivering" && mailbox is null) gesture = "sorting";
        var (x, z) = Destination(m, target, progress);
        return ReuseIntent(m, m.Goal?.Activity ?? target.Activity, m.GoalNarrative, x, z, travelling, inside, vehicle, vehicleId,
            m.Partner, target.Id, target.Id.StartsWith("bed-", StringComparison.Ordinal) && m.Stage == "Perform" ? "sleeping" : gesture,
            m.CommitmentUntil, m.PlanView, progress, mailbox);
    }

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
    private bool AtPlatform => PhysicalTrainSchedule.Sample(now).State == PhysicalTrainSchedule.Phase.AtPlatform;
    private double NextPlatformTransition()
    {
        for (var offset = 1; offset <= 240; offset++)
        {
            var t = Math.Floor(now) + offset;
            if (PhysicalTrainSchedule.Sample(t).State == PhysicalTrainSchedule.Phase.AtPlatform &&
                PhysicalTrainSchedule.Sample(t - 1).State != PhysicalTrainSchedule.Phase.AtPlatform) return t;
        }
        throw new InvalidOperationException("Shared train schedule has no bounded next platform arrival.");
    }
    private double PlatformDeparture()
    {
        for (var offset = 1; offset <= 240; offset++)
        {
            var t = Math.Floor(now) + offset;
            if (PhysicalTrainSchedule.Sample(t).State != PhysicalTrainSchedule.Phase.AtPlatform) return t;
        }
        throw new InvalidOperationException("Shared train schedule has no bounded platform departure.");
    }
    private static bool InHours(double value, double opens, double closes) =>
        opens <= closes ? value >= opens && value < closes : value >= opens || value < closes;
    private static double Distance(double x, double z, double tx, double tz) => Math.Sqrt((x - tx) * (x - tx) + (z - tz) * (z - tz));
    private static double Clamp(double value) => Math.Clamp(value, 0, 1);
    private static NeedDelta DefaultNeedDeltas(string activity) => activity switch
    {
        "eat" => new(Hunger: -.6),
        "rest" => new(Fatigue: -.5, Comfort: -.25),
        "socialize" => new(Social: -.32),
        "read" or "explore" => new(Stimulation: -.5),
        "shelter" => new(Safety: -.6, Comfort: -.6),
        "work" or "deliver" => new(Stimulation: -.25, WorkObligation: -.6),
        _ => new(Stimulation: -.25)
    };
    private static string FormatNeedDeltas(NeedDelta d) => string.Join("; ",
        new (string Label, double Value)[] { ("hunger", d.Hunger), ("fatigue", d.Fatigue), ("social", d.Social),
            ("stimulation", d.Stimulation), ("safety", d.Safety), ("work obligation", d.WorkObligation), ("comfort", d.Comfort) }
        .Where(item => item.Value != 0).Select(item => item.Label + " " + item.Value.ToString("+0.##;-0.##;0", CultureInfo.InvariantCulture)));
    private static string F(double value) => value.ToString("0.000", CultureInfo.InvariantCulture);
    private static InspectorRow Row(string label, double value) => new(label, F(value), value);
}
