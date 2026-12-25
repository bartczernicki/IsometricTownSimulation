using System.Globalization;
using System.Text.Json.Serialization;
using IsometricTownSimulation.Intelligence.DecisionMaking;

namespace IsometricTownSimulation.Intelligence;

/// <summary>One inspector entry, optionally backed by a recorded probabilistic decision.</summary>
public sealed record InspectorRow(string Label, string Value, double? Fraction = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DecisionTrace? Trace { get; init; }

    /// <summary>Shows two decimal places without rounding a possible choice to impossible or certain.</summary>
    /// <param name="probability">Selection probability from zero to one.</param>
    /// <returns>An invariant percentage or an inequality near zero and one.</returns>
    internal static string Chance(double probability) => probability switch
    {
        > 0 and < .00005 => "<0.01%",
        >= .99995 and < 1 => ">99.99%",
        _ => probability.ToString("0.00%", CultureInfo.InvariantCulture)
    };
}
