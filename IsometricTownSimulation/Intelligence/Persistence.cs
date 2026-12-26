using System.Text.Json;
using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Intelligence.Memory;
using IsometricTownSimulation.Intelligence.Social;
using IsometricTownSimulation.Layouts;

namespace IsometricTownSimulation.Intelligence;

public sealed partial class IntelligenceWorld
{
    /// <summary>
    /// Captures the town's cognitive state, including random streams, decision evidence, events and civilian
    /// reservations. Controller assignments are rebuilt separately.
    /// </summary>
    /// <returns>A version 2 JSON snapshot for a world with matching seed and capacities.</returns>
    public string ExportMemory()
    {
        // Convert needs, emotions and reservations to the existing save records
        // here. This keeps the JSON format stable and moves those allocations
        // out of the simulation loop.
        var data = new WorldMemory
        {
            Version = 2, Seed = seed, Capacity = minds.Length, VehicleCapacity = vehicleCapacity, Elapsed = now,
            RandomState = random.State, EventSequence = eventSequence, DecisionSequence = decisionSequence,
            Hour = hour, PreviousHour = previousHour,
            Weather = weather, Randomness = randomness, Sociability = sociability, EventFrequency = eventFrequency,
            BaseRecall = baseRecall, TravelVariation = travelVariation,
            TrainUntil = trainUntil, ConversationCount = conversationCount, Stopped = new(stopped), CascadeCooldown = new(cascadeCooldown),
            Custody = new(Custody),
            // Saturday appointments are rebuilt from the clock. A playground
            // place held for recess must not reappear as a separate errand.
            Affordances = affordances.Where(a => a.Slots.Count > 0).OrderBy(a => a.Id, StringComparer.Ordinal)
                .Select(a => new AffordanceMemory { Id = a.Id, Reservations = a.Slots.Where(slot => !minds[slot.ResidentId].OnDuty)
                    .Select(static slot => slot.Snapshot()).ToList() }).Where(a => a.Reservations.Count > 0).ToList(),
            Events = events.Select(e => new EventMemory { Id = e.Id, Kind = e.Kind, Title = e.Title, X = e.X, Z = e.Z,
                Started = e.Started, Expires = e.Expires, TargetId = e.TargetId, IsFallenCargo = e.IsFallenCargo,
                Resolved = e.Resolved, Resolution = e.Resolution }).ToList(),
            Residents = minds.Select(m => new ResidentMemory
            {
                Id = m.Identity.Id, RandomState = m.Random.State, Needs = m.Needs.ToRecord(), Emotion = m.Emotion.ToRecord(),
                Memories = m.Memory.Snapshot(), Relationships = [.. m.Relationships.Values], Information = [.. m.Memory.Information.Values],
                Decisions = m.Decisions.History.Save(), ArchivedDecisions = m.Memory.ArchivedDecisions(),
                Routines = m.Decisions.SaveRoutines(),
                Discovered = [.. m.Memory.Discovered.Ordered], Preferences = new(m.Preferences), Cooldowns = new(m.Cooldowns),
                CommitmentUntil = m.CommitmentUntil, NextThink = m.NextThink, HasTools = m.HasTools,
                GoalId = m.OnDuty ? null : m.Goal?.Id, Plan = m.OnDuty ? [] : [.. m.Plan], PlanIndex = m.OnDuty ? 0 : m.PlanIndex,
                Stage = m.OnDuty ? "Idle" : m.Stage, PerformUntil = m.OnDuty ? 0 : m.PerformUntil, GoalStarted = m.OnDuty ? 0 : m.GoalStarted,
                PartnerId = m.Partner, LastDecay = m.LastDecay, Reason = m.Reason,
                CarriedItem = m.CarriedItem, CarryUntil = m.CarryUntil
            }).ToList()
        };
        return MemorySnapshot.Serialize(data);
    }

    /// <summary>
    /// Migrates and checks saved state in an isolated world before applying it here. Surviving goals wait for
    /// new observations before replanning.
    /// </summary>
    /// <param name="json">Version 2 memory JSON with the same seed and resident and vehicle capacities.</param>
    /// <exception cref="InvalidDataException">The input is empty, exceeds 32 million characters, is malformed or fails snapshot validation.</exception>
    public void ImportMemory(string json)
    {
        if (string.IsNullOrWhiteSpace(json) || json.Length > MemorySnapshot.CharacterLimit)
            throw new InvalidDataException("Memory JSON is empty or exceeds thirty-two million characters.");
        WorldMemory data;
        try
        {
            data = JsonSerializer.Deserialize(json, IntelligenceJsonContext.Default.WorldMemory) ??
                throw new InvalidDataException("Memory JSON must contain an object.");
            MemorySnapshot.UnpackResidents(data, minds.Length);
        }
        catch (JsonException e) { throw new InvalidDataException("Malformed or unsupported memory JSON.", e); }
        // Earlier v2 towns knew the general store. Keep their histories, but
        // cancel shopping trips and reservations before validating the new map.
        if (data.Residents != null)
            foreach (var r in data.Residents)
            {
                if (r?.Discovered?.Remove("general") == true && !r.Discovered.Contains("police")) r.Discovered.Add("police");
                if (r?.GoalId != "general") continue;
                r.GoalId = null;
                r.Plan = [];
                r.PlanIndex = 0;
                r.Stage = "Idle";
                r.Reason = "The general store has closed.";
            }
        data.Affordances?.RemoveAll(a => a?.Id == "general");
        // Validate against an isolated same-seed registry first. A bad import cannot partially mutate the live world.
        var candidate = new IntelligenceWorld(seed, minds.Length, vehicleCapacity, expanded, profile);
        candidate.ValidateMemory(data);
        candidate.RestoreMemory(data);
        RestoreMemory(data);
    }

    /// <summary>
    /// Registers saved incidents in a temporary world and checks identities, bounds, references, decision
    /// evidence and reservations.
    /// </summary>
    /// <param name="d">Migrated snapshot to check against this world's seed and destination catalog.</param>
    /// <exception cref="InvalidDataException">The snapshot is incompatible with this world or contains inconsistent state.</exception>
    private void ValidateMemory(WorldMemory d)
    {
        static void Require(bool condition, string message) { if (!condition) throw new InvalidDataException(message); }
        static bool Unit(double v) => double.IsFinite(v) && v >= 0 && v <= 1;
        static bool Time(double v) => double.IsFinite(v) && v >= 0;
        static bool Text(string? value) => value is not null && value.Length <= 4096;
        Require(d.Version == 2, "Unsupported memory version; expected version 2.");
        Require(d.Seed == seed, "Memory seed does not match the world's identity seed.");
        Require(d.Capacity == minds.Length && d.VehicleCapacity == vehicleCapacity, "Memory population/vehicle capacities do not match.");
        Require(Time(d.Elapsed) && Time(d.TrainUntil) && d.EventSequence >= 0 && d.ConversationCount >= 0 &&
            d.DecisionSequence is >= 0 and < long.MaxValue &&
            d.Hour >= 0 && d.Hour < 24 && d.PreviousHour >= -1 && d.PreviousHour < 24 &&
            double.IsFinite(d.Hour) && double.IsFinite(d.PreviousHour), "Invalid world clock or counters.");
        Require(Text(d.Weather) && double.IsFinite(d.Randomness) && d.Randomness is >= 0 and <= 3 &&
            double.IsFinite(d.BaseRecall) && d.BaseRecall is >= 0 and <= 1 &&
            double.IsFinite(d.TravelVariation) && d.TravelVariation is >= 0 and <= .5 &&
            double.IsFinite(d.Sociability) && d.Sociability is >= 0 and <= 3 &&
            double.IsFinite(d.EventFrequency) && d.EventFrequency is >= 0 and <= 3, "Invalid saved configuration.");
        Require(d.Residents is not null && d.Residents.Count == minds.Length && d.Residents.All(r => r is not null) &&
            d.Residents.Select(r => r.Id).Order().SequenceEqual(Enumerable.Range(0, minds.Length)), "Residents must contain each identity exactly once.");
        Require(d.Events is not null && d.Events.Count <= 48 && d.Events.All(e => e is not null) &&
            d.Events.Count(e => !e.Resolved) <= 16 && d.Events.Select(e => e.Id).Distinct().Count() == d.Events.Count, "Invalid event collection.");
        foreach (var e in d.Events!)
        {
            Require(Text(e.Id) && e.Id.StartsWith("event-", StringComparison.Ordinal) &&
                int.TryParse(e.Id.AsSpan(6), out var sequence) && sequence >= 0 && sequence < d.EventSequence,
                "Invalid event identifier/sequence.");
            Require(e.Kind is "breakdown" or "congestion" or "gathering" or "rain" or "train" or "emergency" or "fight" or "arrest", "Invalid event kind.");
            Require(!e.IsFallenCargo || e.Kind == "emergency" && e.TargetId is null, "Invalid fallen cargo incident.");
            Require(Text(e.Title) && Text(e.Resolution) && double.IsFinite(e.X) && double.IsFinite(e.Z) &&
                Math.Abs(e.X) <= 10000 && Math.Abs(e.Z) <= 10000 && Time(e.Started) && e.Started <= d.Elapsed &&
                Time(e.Expires) && e.Expires > e.Started, "Invalid incident data.");
            RegisterEvent(EventFromMemory(e));
        }
        var residentsById = d.Residents!.ToDictionary(r => r.Id);
        var decisionIds = new HashSet<long>();
        string[] stages = ["Idle", "Navigate", "Ready", "Acquire", "Perform", "Greeting", "Conversation", "Walk to vehicle", "Board vehicle",
            "Drive / park", "Exit vehicle", "Walk last leg", "Await repair", "Await vehicle observation", "Await fresh observation"];
        foreach (var r in d.Residents!)
        {
            Require(r.CarriedItem is "" or "shopping-bag" or "bread" or "book" or "newspaper" && Time(r.CarryUntil), "Invalid carried item.");
            var n = r.Needs;
            Require(n is not null && Unit(n.Hunger) && Unit(n.Fatigue) && Unit(n.Social) && Unit(n.Stimulation) &&
                Unit(n.Safety) && Unit(n.WorkObligation) && Unit(n.Comfort), $"Invalid bounded needs for resident {r.Id}.");
            Require(r.Emotion is not null && double.IsFinite(r.Emotion.Valence) && r.Emotion.Valence is >= -1 and <= 1 &&
                Unit(r.Emotion.Arousal) && Unit(r.Emotion.Stress), "Invalid emotion.");
            Require(Time(r.CommitmentUntil) && Time(r.NextThink) && Time(r.PerformUntil) && Time(r.GoalStarted) &&
                Time(r.LastDecay) && r.LastDecay <= d.Elapsed && Text(r.Reason) && stages.Contains(r.Stage), "Invalid cognitive clock/stage.");
            Require(r.Memories is not null && r.Memories.Count <= MemoryRetention.EntryLimit && r.Memories.All(m => m is not null &&
                Time(m.At) && m.At <= d.Elapsed && Unit(m.Salience) && Text(m.Text) && Text(m.Kind) &&
                (m.OtherId is null || m.OtherId >= 0 && m.OtherId < minds.Length) &&
                (m.Decision is null || m.Kind == "decision" && DecisionValidation.IsValid(m, r.GoalId, d, decisionIds))) &&
                DecisionValidation.HistoryValid(r, d, decisionIds) &&
                r.Routines?.IsValid(d.DecisionSequence) != false, "Invalid episodic/decision memory.");
            EligibilityArchive.Restore(r, byAffordance, d.EventSequence);
            Require(r.Relationships is not null && r.Relationships.Count <= RelationshipDynamics.Capacity &&
                r.Relationships.All(v => v is not null) &&
                r.Relationships.Select(v => v.OtherId).Distinct().Count() == r.Relationships.Count &&
                r.Relationships.All(v => v.OtherId >= 0 && v.OtherId < minds.Length && v.OtherId != r.Id &&
                    Unit(v.Trust) && Unit(v.Affinity) && v.Conversations >= 0 && Time(v.LastMet) && v.LastMet <= d.Elapsed), "Invalid relationships.");
            Require(r.Information is not null && r.Information.Count <= KnowledgeSharing.InformationLimit &&
                r.Information.All(i => i is not null) &&
                r.Information.Select(i => i.EventId).Distinct().Count() == r.Information.Count &&
                r.Information.All(i => events.Any(e => e.Id == i.EventId) && Time(i.Learned) && i.Learned <= d.Elapsed && Unit(i.Confidence) &&
                    (i.SourceId is null || i.SourceId >= 0 && i.SourceId < minds.Length)), "Invalid information collection.");
            // Retired incidents may remain in bounded episodic memory; discovered affordances may not be fabricated.
            Require(r.Discovered is not null && r.Discovered.Count <= 200 && r.Discovered.Distinct().Count() == r.Discovered.Count &&
                r.Discovered.All(id => byAffordance.ContainsKey(id) || id.StartsWith("respond-event-", StringComparison.Ordinal)), "Invalid discovered affordances.");
            Require(r.Preferences is not null && r.Preferences.Count <= 20 &&
                r.Preferences.All(kv => Text(kv.Key) && double.IsFinite(kv.Value) && kv.Value is >= -1 and <= 1), "Invalid preferences.");
            Require(r.Cooldowns is not null && r.Cooldowns.Count <= minds.Length &&
                r.Cooldowns.All(kv => kv.Key >= 0 && kv.Key < minds.Length && kv.Key != r.Id && Time(kv.Value)), "Invalid social cooldowns.");
            Require(r.Plan is not null && r.Plan.Count <= 4 && r.PlanIndex >= 0 && r.PlanIndex <= r.Plan.Count, "Invalid GOAP plan/index.");
            Require(r.GoalId is null || byAffordance.ContainsKey(r.GoalId), "Unknown saved goal.");
            if (r.GoalId is not null)
            {
                var goal = byAffordance[r.GoalId];
                Require(goal.Id is not ("catch" or "hopscotch" or "play") || minds[r.Id].Identity.Appearance?.Category == "child",
                    "The playground is reserved for children.");
                Require(goal.ResidentId is null || goal.ResidentId == r.Id, "Saved goal belongs to another resident.");
                foreach (var a in r.Plan!)
                    Require(a is not null && byAffordance.ContainsKey(a.AffordanceId) && Text(a.Preconditions) && Text(a.Effects) &&
                        (a.Name is "Navigate supply" or "Acquire tools" ? a.AffordanceId == "hardware" :
                            a.Name == "Navigate goal" || a.Name == "Perform " + goal.Activity ? a.AffordanceId == goal.Id : false), "Invalid GOAP operator.");
            }
            Require(r.PartnerId is null || r.PartnerId >= 0 && r.PartnerId < minds.Length && r.PartnerId != r.Id &&
                residentsById[r.PartnerId.Value].PartnerId == r.Id && r.Stage is "Greeting" or "Conversation" && r.GoalId is null,
                "Saved conversation is not reciprocal.");
        }
        foreach (var r in d.Residents!)
            if (r.Decisions?.FirstOrDefault(d => d.Outcome == DecisionOutcome.Pending)?.SocialEvidence is { } invitation)
                Require(DecisionValidation.Paired(invitation, residentsById[invitation.PartnerId]),
                    "Pending conversation evidence is not reciprocal.");
        Require(d.Custody is not null && d.Custody.Count <= 4 &&
            d.Custody.All(kv => kv.Key >= 0 && kv.Key < minds.Length && residents[kv.Key].Appearance?.Category != "child" &&
                residents[kv.Key].Role != "officer" && Time(kv.Value) &&
                kv.Value <= d.Elapsed + 4 / TownSimulation.TownHoursPerSecond + .05), "Invalid jail register.");
        Require(d.Stopped is not null && d.Stopped.Count <= vehicleCapacity &&
            d.Stopped.All(kv => kv.Key >= 0 && kv.Key < vehicleCapacity && Time(kv.Value)), "Invalid stopped traffic timers.");
        Require(d.CascadeCooldown is not null && d.CascadeCooldown.Count <= 16 &&
            d.CascadeCooldown.All(kv => Text(kv.Key) && Time(kv.Value)), "Invalid cascade timers.");
        Require(d.Affordances is not null && d.Affordances.Count <= affordances.Count &&
            d.Affordances.All(a => a is not null) &&
            d.Affordances.Select(a => a.Id).Distinct().Count() == d.Affordances.Count, "Invalid saved reservations.");
        foreach (var a in d.Affordances!)
        {
            Require(a is not null && byAffordance.ContainsKey(a.Id) && a.Reservations is not null, "Unknown reservation affordance.");
            Require(a!.Reservations!.Count <= byAffordance[a.Id].Capacity &&
                a.Reservations.All(r => r is not null) &&
                a.Reservations.Select(r => r.ResidentId).Distinct().Count() == a.Reservations.Count &&
                a.Reservations.All(r => r.ResidentId >= 0 && r.ResidentId < minds.Length && Time(r.Until) &&
                    (byAffordance[a.Id].ResidentId is null || byAffordance[a.Id].ResidentId == r.ResidentId)), "Invalid reservation capacity/identity.");
        }
    }

    // v2 saves keep human-readable memories alongside stable venue IDs.
    private static string CurrentVenueNames(string text) =>
        text.Replace("the Night Owl", "Ott’s Bar", StringComparison.OrdinalIgnoreCase)
            .Replace("Night Owl", "Ott’s Bar", StringComparison.OrdinalIgnoreCase);

    private static TownEvent EventFromMemory(EventMemory e) => new()
    {
        Id = e.Id, Kind = e.Kind, Title = CurrentVenueNames(e.Title), X = e.X, Z = e.Z, Started = e.Started, Expires = e.Expires,
        TargetId = e.TargetId, IsFallenCargo = e.IsFallenCargo, Resolved = e.Resolved, Resolution = CurrentVenueNames(e.Resolution)
    };

    /// <summary>
    /// Restores clocks, random streams, events and resident histories. Clears transient plans and
    /// reservations so travel can resume from fresh observations.
    /// </summary>
    /// <param name="d">Snapshot already validated against the town's identities and destinations.</param>
    private void RestoreMemory(WorldMemory d)
    {
        SetFuelService(null, null);
        foreach (var a in publicAffordances.Where(a => a.EventId is not null).ToArray())
        {
            publicAffordances.Remove(a);
            affordances.Remove(a);
            byAffordance.Remove(a.Id);
        }
        events.Clear();
        eventsById.Clear();
        eventSummary = null;
        now = d.Elapsed;
        hour = d.Hour;
        previousHour = d.PreviousHour;
        randomness = d.Randomness;
        baseRecall = d.BaseRecall;
        travelVariation = d.TravelVariation;
        sociability = d.Sociability;
        eventFrequency = d.EventFrequency;
        trainUntil = d.TrainUntil;
        conversationCount = d.ConversationCount;
        random.State = d.RandomState;
        eventSequence = d.EventSequence;
        decisionSequence = d.DecisionSequence;
        stopped.Clear();
        dispute = null;
        Custody.Clear();
        foreach (var item in d.Custody) Custody.Add(item.Key, item.Value);
        foreach (var item in d.Stopped) stopped.Add(item.Key, item.Value);
        cascadeCooldown.Clear();
        foreach (var item in d.CascadeCooldown) cascadeCooldown.Add(item.Key, item.Value);
        const string retiredDistrict = "The incident site is outside the current town boundary.";
        var obsoleteResponses = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var saved in d.Events)
        {
            var e = EventFromMemory(saved);
            if (!e.Resolved && e.Kind == "gathering" && InviteGathering != null)
            {
                // The saved memories survive. The physical crowd and its marks do not.
                obsoleteResponses.Add("respond-" + e.Id, "The group has dispersed.");
                e.Resolved = true;
                e.Resolution = "The group dispersed when the town was reloaded.";
            }
            if (!e.Resolved && e.Kind is "fight" or "arrest")
            {
                e.Resolved = true;
                e.Resolution = "The street incident ended when the town was reloaded.";
            }
            if (expanded && e.Z > TownLayout.NavigableNorth)
            {
                obsoleteResponses["respond-" + e.Id] = retiredDistrict;
                if (!e.Resolved) { e.Resolved = true; e.Resolution = retiredDistrict; }
            }
            // Retain old showers as history. The selected weather belongs
            // to the live controls and cannot change on a seed or memory load.
            else if (e.Kind == "rain")
            {
                obsoleteResponses.Add("respond-" + e.Id, "Weather cleared.");
                if (!e.Resolved) { e.Resolved = true; e.Resolution = "Weather cleared."; }
            }
            RegisterEvent(e);
        }
        foreach (var r in d.Residents)
        {
            var m = minds[r.Id];
            m.Random.State = r.RandomState;
            m.Needs = new(r.Needs);
            m.CarriedItem = r.CarriedItem; m.CarryUntil = r.CarryUntil;
            m.Emotion = new(r.Emotion);
            m.Memory.RestoreEntries(r.Memories.Select(entry => entry.Text.Contains("Night Owl", StringComparison.OrdinalIgnoreCase)
                ? entry with { Text = CurrentVenueNames(entry.Text) } : entry), r.ArchivedDecisions);
            m.Relationships.Clear(); foreach (var relation in r.Relationships) m.Relationships.Add(relation.OtherId, relation);
            m.Memory.Information.Clear(); foreach (var information in r.Information) m.Memory.Information.Add(information.EventId, information);
            m.Memory.Discovered.Clear(); m.Memory.Discovered.UnionWith(r.Discovered);
            // Older histories taught listeners a temporary train response.
            foreach (var information in r.Information)
                if (FindIncident(information.EventId)?.Kind == "train")
                {
                    m.Memory.Discovered.Remove("respond-" + information.EventId);
                    m.Memory.Discovered.Add("platform");
                }
            // Children who knew the playground in older saves also know its new lawn.
            if (expanded && m.Identity.Appearance?.Category == "child" && m.Memory.Discovered.Contains("play"))
                m.Memory.Discovered.UnionWith(["catch", "hopscotch"]);
            m.Preferences.Clear(); foreach (var preference in r.Preferences) m.Preferences.Add(preference.Key, preference.Value);
            m.Cooldowns.Clear(); foreach (var cooldown in r.Cooldowns) m.Cooldowns.Add(cooldown.Key, cooldown.Value);
            m.CommitmentUntil = now;
            m.NextThink = r.NextThink;
            m.HasTools = r.HasTools;
            m.HasRidden = false;
            m.RideMoved = false;
            var retiredGoal = r.GoalId is not null && obsoleteResponses.ContainsKey(r.GoalId);
            m.Goal = r.GoalId is not null && !retiredGoal ? byAffordance[r.GoalId] : null;
            // Resume an old train trip at the real platform under its usual
            // availability and capacity checks when fresh observations arrive.
            if (m.Goal?.EventId is { } eventId && FindIncident(eventId)?.Kind == "train")
                m.Goal = byAffordance["platform"];
            m.Decisions.Restore(now, r, m.Goal?.Id);
            m.Decisions.LoadRoutines(r.Routines);
            m.Slot = null;
            m.SlotGesture = null;
            m.Plan = [];
            m.PlanIndex = 0;
            m.Stage = m.Goal is null ? "Idle" : "Await fresh observation";
            m.PerformUntil = 0;
            m.GoalStarted = now;
            m.LastProgress = now;
            m.LastLeg = null;
            m.InitialTravel = null;
            m.Partner = null;
            m.Playmate = null;
            m.OnDuty = m.Lunch = false;
            m.GreetingUntil = 0;
            m.NextInvitationAt = 0;
            m.LastDecay = r.LastDecay;
            m.Reason = retiredGoal ? obsoleteResponses[r.GoalId!] : CurrentVenueNames(r.Reason);
            m.Choices.Clear();
            var observation = ObservationOf(r.Id);
            m.Intent = Idle(m, observation);
        }
        foreach (var a in affordances) { a.Slots.Clear(); a.Occupancy = 0; }
        foreach (var a in affordances)
            a.Available = a.Enabled && ScheduleEntry.InHours(hour, a.Opens, a.Closes) && (a.Id != "platform" || AtPlatform) &&
                (!NeedsDryWeather(a.Id) || !EffectiveRain) &&
                (a.EventId is null || events.Any(e => e.Id == a.EventId && !e.Resolved));
        foreach (var e in events) e.KnownBy = minds.Count(m => m.Memory.Information.ContainsKey(e.Id));
    }
}
