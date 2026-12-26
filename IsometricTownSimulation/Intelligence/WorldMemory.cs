using System.Text.Json.Serialization;

namespace IsometricTownSimulation.Intelligence;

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
    public long DecisionSequence { get; set; }
    public double Hour { get; set; }
    public double PreviousHour { get; set; }
    public string Weather { get; set; } = "clear";
    public double Randomness { get; set; }
    public double BaseRecall { get; set; } = IntelligenceWorld.DefaultBaseRecall;
    public double TravelVariation { get; set; } = IntelligenceWorld.DefaultTravelVariation;
    public double Sociability { get; set; }
    public double EventFrequency { get; set; }
    public double TrainUntil { get; set; }
    public int ConversationCount { get; set; }
    public Dictionary<int, double> Stopped { get; set; } = [];
    public Dictionary<int, double> Custody { get; set; } = [];
    public Dictionary<string, double> CascadeCooldown { get; set; } = [];
    public List<AffordanceMemory> Affordances { get; set; } = [];
    public List<ResidentMemory> Residents { get; set; } = [];

    /// <summary>Large histories use one bounded gzip-compressed JSON block per resident.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte[][]? PackedResidents { get; set; }

    public List<EventMemory> Events { get; set; } = [];
}
