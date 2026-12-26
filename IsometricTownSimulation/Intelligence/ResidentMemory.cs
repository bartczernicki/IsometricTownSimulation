using System.Text.Json.Serialization;
using IsometricTownSimulation.Intelligence.DecisionMaking;

namespace IsometricTownSimulation.Intelligence;

public sealed class ResidentMemory
{
    public string CarriedItem { get; set; } = "";
    public double CarryUntil { get; set; }
    public int Id { get; set; }
    public ulong RandomState { get; set; }
    public Needs Needs { get; set; } = new(.2, .2, .2, .2, .1);
    public Emotion Emotion { get; set; } = new(0, .2, .1);
    public List<MemoryEntry> Memories { get; set; } = [];
    /// <summary>Rule-based commitments and routine draws are independent of the episodes used for learning.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<DecisionRecord>? Decisions { get; set; }

    /// <summary>State of routine choices and counts since the resident began tracking decisions.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RoutineState? Routines { get; set; }

    /// <summary>Recent sampled choices whose episodes have already decayed or been evicted.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<MemoryEntry>? ArchivedDecisions { get; set; }

    /// <summary>The single evicted sample preserved by earlier version 2 towns.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MemoryEntry? RetainedDecision { get; set; }

    /// <summary>Versioned Step 1 evidence keyed by decision ID. Older histories have no draws to restore.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte[]? Eligibility { get; set; }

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
