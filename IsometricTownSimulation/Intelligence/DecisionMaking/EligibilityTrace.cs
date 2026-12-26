using System.Text.Json.Serialization;

namespace IsometricTownSimulation.Intelligence.DecisionMaking;

public enum EligibilityFailure
{
    None, Unavailable, Closed, TrainAbsent, WrongResident, Occupation, Age, Tools, Incident,
    Full, Infeasible, Response, Overlooked, TooLate
}

public enum TravelLimit { None, Goal, Closing, Obligation }

/// <summary>First failed condition, or a pass. Times use simulation seconds (one town minute each).</summary>
public readonly record struct EligibilityOption(string Id, string Name, string Activity,
    EligibilityFailure Failure = EligibilityFailure.None, bool Protected = false, bool Nearby = false,
    double Familiarity = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? RecallDraw = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Mean = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Limit = null,
    TravelLimit Constraint = TravelLimit.None,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? NormalDraw = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Sample = null)
{
    [JsonIgnore] public bool Passed => Failure == EligibilityFailure.None;
    [JsonIgnore] public bool HardPassed => Passed || Failure is EligibilityFailure.Overlooked or EligibilityFailure.TooLate;
    [JsonIgnore] public bool Recalled => Passed || Failure == EligibilityFailure.TooLate;

    public double RecallProbability(double baseRecall) =>
        Nearby || Protected ? 1 : baseRecall + (1 - baseRecall) * Familiarity;
}

/// <summary>Inputs and outcomes at the time of selection. Inspection never replays a draw.</summary>
public sealed record EligibilityTrace(double BaseRecall, double TravelVariation, bool ClockAdvances,
    IReadOnlyList<EligibilityOption> Options)
{
    // For small variations, adding the squared value to 1 loses precision.
    public static double Sigma(double variation) =>
        variation < 1e-7 ? variation : Math.Sqrt(Math.Log(1 + variation * variation));

    internal static double TravelSample(double mean, double sigma, double z) =>
        mean * Math.Exp(sigma * z - sigma * sigma / 2);

    internal bool Validate()
    {
        if (BaseRecall is not (>= 0 and <= 1) || TravelVariation is not (>= 0 and <= .5) ||
            Options is not { Count: > 0 }) return false;
        var sigma = Sigma(TravelVariation);
        foreach (var o in Options)
        {
            if (string.IsNullOrWhiteSpace(o.Id) || string.IsNullOrWhiteSpace(o.Name) ||
                string.IsNullOrWhiteSpace(o.Activity) || !Enum.IsDefined(o.Failure) || !Enum.IsDefined(o.Constraint) ||
                o.Familiarity is not (>= 0 and <= 1) ||
                o.Mean.HasValue != o.Limit.HasValue || o.Mean.HasValue != (o.Constraint != TravelLimit.None) ||
                !ClockAdvances && o.Constraint is TravelLimit.Closing or TravelLimit.Obligation ||
                o.Mean is double mean && (!double.IsFinite(mean) || mean < 0 || !double.IsFinite(o.Limit!.Value)) ||
                (o.Failure == EligibilityFailure.Infeasible) != (o.Mean > o.Limit)) return false;
            if (!o.HardPassed)
            {
                if (o.RecallDraw.HasValue || o.NormalDraw.HasValue || o.Sample.HasValue ||
                    o.Protected || o.Nearby || o.Familiarity != 0 ||
                    o.Mean.HasValue && o.Failure is not (EligibilityFailure.Infeasible or EligibilityFailure.Response))
                    return false;
                continue;
            }
            var p = o.RecallProbability(BaseRecall);
            if (o.RecallDraw.HasValue != (p is > 0 and < 1) ||
                o.RecallDraw is double u && u is not (>= 0 and < 1) ||
                o.Recalled != ((o.RecallDraw ?? 0) < p)) return false;
            var sampled = o.Recalled && !o.Protected && o.Mean > 0 && TravelVariation > 0;
            if (sampled != o.NormalDraw.HasValue || sampled != o.Sample.HasValue ||
                (o.Failure == EligibilityFailure.TooLate) != (o.Sample > o.Limit)) return false;
            if (!sampled) continue;
            var z = o.NormalDraw!.Value;
            var t = o.Sample!.Value;
            if (!double.IsFinite(z) || Math.Abs(z) > 9 || !double.IsFinite(t) || t <= 0 ||
                Math.Abs(TravelSample(o.Mean!.Value, sigma, z) - t) > 1e-12 * t) return false;
        }
        return true;
    }
}
