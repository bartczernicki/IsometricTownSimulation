using System.Text.Json.Serialization;

namespace Americana.Simulation.Intelligence;

public sealed record AgentObservation(int Id, double X, double Z, bool Active, bool Moving, bool Inside, int? VehicleId, string MotionState);
public sealed record VehicleObservation(int Id, int OwnerId, double X, double Z, double Speed, bool Active, bool Parked, bool Broken, string State,
    double Yaw = 0);
public sealed record SemanticAddress(string Id, string Name, double X, double Z);
public sealed record Personality(double Openness, double Conscientiousness, double Extraversion, double Agreeableness,
    double Neuroticism, double Patience, double Curiosity, double Punctuality, double Generosity, double RiskTolerance, double Habit);
public sealed record ResidentIdentity(int Id, string Name, string Occupation, SemanticAddress Home,
    SemanticAddress Workplace, Personality Personality, int? VehicleId, string Role,
    string HomePlaceId = "", int HomeUnit = 0, ResidentAppearance? Appearance = null);
public sealed record ResidentAppearance(string Category, double Height, double Width, int Head, int Body, int Legs, int Footwear, int Hair);
public sealed record InspectorRow(string Label, string Value, double? Fraction = null);
public sealed record InspectorSection(string Title, IReadOnlyList<InspectorRow> Rows);
public sealed record InspectorReport(string Id, string Name, string Occupation, string Behavior, string Reasoning,
    IReadOnlyList<InspectorSection> Sections, string? Destination = null, string[]? RecentMemories = null,
    string? StoryReason = null, string? HomeRoutine = null);
public sealed record PlannedAction(string Name, string AffordanceId, string Preconditions, string Effects);
public sealed record AgentIntent(string Activity, string Narrative, double DestinationX, double DestinationZ,
    bool Travelling, bool Inside, bool WantsVehicle, int? VehicleId, int? PartnerId, string? AffordanceId,
    string Gesture, double CommitmentUntil, IReadOnlyList<PlannedAction> Plan,
    double ActionProgress = 0, int? MailboxIndex = null, string CarriedItem = "");
public sealed record ChoiceEstimate(string AffordanceId, string Activity, double Utility, double Probability, string Reason);
public sealed record Reservation(int ResidentId, double Until);
// The engine renews these every tick. Store them inline and copy to immutable
// public records only when a caller inspects a reservation or saves the town.
internal readonly record struct ReservationSlot(int ResidentId, double Until)
{
    public Reservation Snapshot() => new(ResidentId, Until);
}
public sealed record ScheduleEntry(double StartHour, double EndHour, string Activity, double Importance);
public sealed record DecisionMemory(string SelectedAffordanceId, string Activity, double Utility, double Probability,
    string Reason, IReadOnlyList<ChoiceEstimate> Candidates);
public sealed record MemoryEntry(double At, string Kind, string Text, int? OtherId, string? EventId, double Salience,
    DecisionMemory? Decision = null);
public sealed record Relationship(int OtherId, double Trust, double Affinity, int Conversations, double LastMet);
public sealed record KnownInformation(string EventId, double Learned, int? SourceId, double Confidence);
public sealed record Needs(double Hunger, double Fatigue, double Social, double Stimulation, double Safety,
    double WorkObligation = .2, double Comfort = .2);
public sealed record NeedDelta(double Hunger = 0, double Fatigue = 0, double Social = 0, double Stimulation = 0,
    double Safety = 0, double WorkObligation = 0, double Comfort = 0);
public sealed record Emotion(double Valence, double Arousal, double Stress);

public sealed class SemanticAffordance
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string PlaceId { get; init; }
    public required string Activity { get; init; }
    public double X { get; internal set; }
    public double Z { get; internal set; }
    public int Capacity { get; init; }
    public int Occupancy { get; internal set; }
    public bool Available { get; internal set; } = true;
    public double Duration { get; init; }
    public string Preconditions { get; init; } = "";
    public string Effects { get; init; } = "";
    public NeedDelta NeedDeltas { get; init; } = new();
    public bool UsesActivityDefaultEffects { get; init; }
    public double Opens { get; init; }
    public double Closes { get; init; } = 24;
    public bool Indoor { get; init; }
    public int? ResidentId { get; init; }
    public string? EventId { get; init; }
    public bool Enabled { get; internal set; } = true;
    internal List<ReservationSlot> Slots { get; } = [];
    // Most destinations are never inspected. Create the read-only wrapper
    // on first access and keep it attached to the same list across renewals.
    private ReservationView? reservationView;
    public IReadOnlyList<Reservation> Reservations => reservationView ??= new(Slots);

    // A retained view follows arrivals and departures. An individual reservation
    // read from that view keeps the expiry it had when it was read.
    private sealed class ReservationView(List<ReservationSlot> slots) : IReadOnlyList<Reservation>
    {
        public int Count => slots.Count;
        public Reservation this[int index] => slots[index].Snapshot();
        public IEnumerator<Reservation> GetEnumerator()
        {
            foreach (var slot in slots) yield return slot.Snapshot();
        }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}

/// <summary>
/// Represents an event in the town, such as a vehicle breakdown, rain shower, or gathering.
/// </summary>
/// <remarks>
/// The event records its location and uses elapsed simulation seconds for
/// <see cref="Started"/> and <see cref="Expires"/>. Residents can learn about it by
/// witnessing it or hearing about it from others. <see cref="KnownBy"/> counts the residents
/// who currently retain that information. When the event ends or expires, the world sets
/// <see cref="Resolved"/> and records the outcome in <see cref="Resolution"/>.
/// </remarks>
public sealed class TownEvent
{
    public required string Id { get; init; }
    public required string Kind { get; init; }
    public required string Title { get; init; }
    public double X { get; init; }
    public double Z { get; init; }
    public double Started { get; init; }
    public double Expires { get; init; }
    public int? TargetId { get; init; }
    public bool Resolved { get; internal set; }
    public int KnownBy { get; internal set; }
    public string Resolution { get; internal set; } = "";
}

/// <summary>
/// Reports current world counts and cumulative decision-making and social activity
/// from <see cref="IntelligenceWorld.Metrics"/>.
/// </summary>
/// <param name="ActiveResidents">Resident observations marked active in the current step.</param>
/// <param name="VehicleOwners">Registered residents assigned a vehicle, including inactive residents.</param>
/// <param name="CognitiveUpdates">Scheduled resident cognition updates counted so far.</param>
/// <param name="PlannerExpansions">Search nodes expanded across goal-oriented action planning runs.</param>
/// <param name="PerceptionCandidates">Nearby resident samples examined across perception passes.</param>
/// <param name="Conversations">Accepted one-to-one invitations and group news exchanges recorded so far.</param>
/// <param name="Reservations">Current reservations across all activity opportunities.</param>
/// <param name="Memories">Memory entries currently retained across all residents.</param>
/// <param name="Relationships">Relationship entries currently stored by all residents. Each resident's entry is counted separately.</param>
/// <param name="KnownInformation">Known event entries currently stored across all residents.</param>
/// <param name="UnresolvedEvents">Town events currently awaiting resolution.</param>
public sealed record IntelligenceMetrics(int ActiveResidents, int VehicleOwners, long CognitiveUpdates,
    long PlannerExpansions, long PerceptionCandidates, int Conversations, int Reservations, int Memories,
    int Relationships, int KnownInformation, int UnresolvedEvents);
public sealed record DebugPoint(string Id, double X, double Z, string Label);
public sealed record DebugLink(int FromId, int ToId, double Strength, string Kind);
public sealed record IntelligenceDebug(string Mode, IReadOnlyList<DebugPoint> Points, IReadOnlyList<DebugLink> Links,
    IReadOnlyList<string> Notes);
public sealed record TrainSchedule(double NextHour, bool Arriving, double Until, double NextElapsed = 42);

// Explicit mutable DTOs keep persistence source-generated and independent of engine implementation details.
public sealed class WorldMemory
{
    public int Version { get; set; }
    public int Seed { get; set; }
    public int Capacity { get; set; }
    public int VehicleCapacity { get; set; }
    public double Elapsed { get; set; }
    public ulong RandomState { get; set; }
    public int EventSequence { get; set; }
    public double Hour { get; set; }
    public double PreviousHour { get; set; }
    public string Weather { get; set; } = "clear";
    public double Randomness { get; set; }
    public double Sociability { get; set; }
    public double EventFrequency { get; set; }
    public double TrainUntil { get; set; }
    public int ConversationCount { get; set; }
    public Dictionary<int, double> Stopped { get; set; } = [];
    public Dictionary<int, double> Custody { get; set; } = [];
    public Dictionary<string, double> CascadeCooldown { get; set; } = [];
    public List<AffordanceMemory> Affordances { get; set; } = [];
    public List<ResidentMemory> Residents { get; set; } = [];
    public List<EventMemory> Events { get; set; } = [];
}
public sealed class ResidentMemory
{
    public string CarriedItem { get; set; } = "";
    public double CarryUntil { get; set; }
    public int Id { get; set; }
    public ulong RandomState { get; set; }
    public Needs Needs { get; set; } = new(.2, .2, .2, .2, .1);
    public Emotion Emotion { get; set; } = new(0, .2, .1);
    public List<MemoryEntry> Memories { get; set; } = [];
    public List<Relationship> Relationships { get; set; } = [];
    public List<KnownInformation> Information { get; set; } = [];
    public List<string> Discovered { get; set; } = [];
    public Dictionary<string, double> Preferences { get; set; } = [];
    public Dictionary<int, double> Cooldowns { get; set; } = [];
    public double CommitmentUntil { get; set; }
    public double NextThink { get; set; }
    public bool HasTools { get; set; }
    public string? GoalId { get; set; }
    public List<PlannedAction> Plan { get; set; } = [];
    public int PlanIndex { get; set; }
    public string Stage { get; set; } = "Idle";
    public double PerformUntil { get; set; }
    public double GoalStarted { get; set; }
    public int? PartnerId { get; set; }
    public double LastDecay { get; set; }
    public string Reason { get; set; } = "";
}
public sealed class AffordanceMemory
{
    public string Id { get; set; } = "";
    public List<Reservation> Reservations { get; set; } = [];
}
public sealed class EventMemory
{
    public string Id { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Title { get; set; } = "";
    public double X { get; set; }
    public double Z { get; set; }
    public double Started { get; set; }
    public double Expires { get; set; }
    public int? TargetId { get; set; }
    public bool Resolved { get; set; }
    public string Resolution { get; set; } = "";
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(WorldMemory))]
internal partial class IntelligenceJsonContext : JsonSerializerContext;
