using System.Text.Json.Serialization;

namespace IsometricTownSimulation.Intelligence;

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
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsFallenCargo { get; set; }
    public bool Resolved { get; set; }
    public string Resolution { get; set; } = "";
}
