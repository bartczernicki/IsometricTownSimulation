using System.Globalization;
using IsometricTownSimulation.Components.Decisions.Journey;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Intelligence.DecisionMaking;

namespace IsometricTownSimulation.Components.Decisions;

/// <summary>Formats the same recorded points on the card, in the comparison and in help.</summary>
internal static class DecisionNumbers
{
    internal static string UtilityFormula(DecisionRecord record) =>
        $"Utility ({JourneyGraph.Plan(record)}) = sum of all positive and negative points";

    internal static string WeightFormula(DecisionRecord record) =>
        $"Weight ({JourneyGraph.Plan(record)}) = exp((utility − highest utility) ÷ temperature)";

    internal static string ProbabilityFormula(DecisionRecord record) =>
        $"Probability ({JourneyGraph.Plan(record)}) = weight ÷ total weight";

    internal static string WeightSum(DecisionTrace trace, double highest, double total)
    {
        var terms = trace.Candidates.Select(c => DecisionMath.Weight(c.Utility, highest, trace.Temperature));
        if (trace.Candidates.Count < trace.CandidateCount)
            terms = terms.Append(total * trace.OtherProbability);
        return string.Join(" + ", terms.Select(w => Points(w, 5)));
    }

    internal static string ChoiceName(DecisionTrace trace, ChoiceEstimate choice)
    {
        var name = choice.DisplayName ?? choice.AffordanceId;
        return trace.Candidates.Any(c => c.Activity != choice.Activity && c.DisplayName == name)
            ? $"{JourneyGraph.ActionAt(choice.Activity)} {name}" : name;
    }

    // A single 0.05 slider step changes the temperature by 0.0375.
    internal static string Setting(double value) => value.ToString("0.00######", CultureInfo.InvariantCulture);

    // Tables can use bounds like <0.01%. Arithmetic needs a number, even near 0% or 100%.
    internal static string FormulaPercent(double value)
    {
        if (value is > 0 and < .00005)
            return (100 * value).ToString("G3", CultureInfo.InvariantCulture) + "%";
        if (value is >= .99995 and < 1)
        {
            // Keep three significant digits of the gap to 100%.
            var places = Math.Min(14, (int)Math.Ceiling(-Math.Log10(1 - value)));
            return (100 * value).ToString($"F{places}", CultureInfo.InvariantCulture) + "%";
        }
        return DecisionExplanation.Percent(value);
    }

    internal static string Points(double value, int digits = 4, bool signed = false)
    {
        var magnitude = Math.Abs(value);
        var format = magnitude > 0 && magnitude < .5 * Math.Pow(10, -digits) ? "0.##E0" : $"F{digits}";
        var sign = value < 0 ? "−" : signed && value > 0 ? "+" : "";
        return sign + magnitude.ToString(format, CultureInfo.InvariantCulture);
    }

    internal static string Direction(double value) => value switch
    {
        > 0 => "decision-gain",
        < 0 => "decision-cost",
        _ => ""
    };

    internal static string Equation(ChoiceEstimate choice)
    {
        if (choice.UtilityBreakdown is not { } breakdown) return $"Only the total score of {Points(choice.Utility)} was recorded.";
        var terms = DecisionMath.Factors.Select(f => f.Contribution(breakdown)).Where(v => v != 0)
            .Select((v, i) => i == 0 ? Points(v) : (v < 0 ? "− " : "+ ") + Points(Math.Abs(v)));
        return $"{string.Join(" ", terms.DefaultIfEmpty("0"))} ≈ {Points(choice.Utility)}";
    }
}
