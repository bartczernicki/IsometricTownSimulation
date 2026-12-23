using System.Text.Json.Serialization;

namespace IsometricTownSimulation.Intelligence.DecisionMaking;

/// <summary>
/// Records the signed utility points contributed by each factor when a resident evaluated
/// a destination. Positive points attract the resident and negative points discourage the visit.
/// </summary>
/// <remarks>
/// Each amount already includes its weight. For example, schedule includes punctuality,
/// familiarity includes habit and travel cost includes patience. Zero contributions are
/// omitted from saved histories and default to zero when read back.
/// </remarks>
public readonly record struct UtilityBreakdown
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double Hunger { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double Fatigue { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double Social { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double Stimulation { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double Safety { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double Comfort { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double WorkObligation { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double Personality { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double Schedule { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double Preference { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double Familiarity { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double TravelCost { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double Weather { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double Assistance { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double Destination { get; init; }

    /// <summary>
    /// Sums the grouped contributions. The scorer retains its original arithmetic order
    /// for seeded choices, so the last few floating-point digits may differ.
    /// </summary>
    [JsonIgnore]
    public double Total => Hunger + Fatigue + Social + Stimulation + Safety + Comfort + WorkObligation +
        Personality + Schedule + Preference + Familiarity + TravelCost + Weather + Assistance + Destination;
}
