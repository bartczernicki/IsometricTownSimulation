namespace IsometricTownSimulation.Intelligence.DecisionMaking;

/// <summary>
/// Converts eligible activity scores into a probability distribution and samples the next goal.
/// Each world owns one selector. Inspecting or reconsidering choices consumes no random draws.
/// </summary>
internal sealed class ActivitySelection
{
    private double[] weights = new double[32];
    private ActivityScore[] scores = new ActivityScore[32];

    internal static double Temperature(double randomness) => .12 + .75 * randomness;

    /// <summary>Reserves enough scratch space for the current evaluation, including any closed sites.</summary>
    internal Span<ActivityScore> ScoreBuffer(int capacity)
    {
        if (capacity > scores.Length) scores = new ActivityScore[capacity * 2];
        return scores.AsSpan(0, capacity);
    }

    /// <summary>Assigns probabilities in candidate order, preserving the scores for the inspector.</summary>
    internal List<ChoiceEstimate> AssignProbabilities(ReadOnlySpan<ActivityScore> candidates, double temperature)
    {
        if (candidates.Length > weights.Length) weights = new double[candidates.Length * 2];
        var probabilities = weights.AsSpan(0, candidates.Length);
        for (var i = 0; i < candidates.Length; i++) probabilities[i] = candidates[i].Utility;
        DecisionPolicy.SoftmaxInPlace(probabilities, temperature);
        var choices = new List<ChoiceEstimate>(candidates.Length);
        for (var i = 0; i < candidates.Length; i++)
            choices.Add(candidates[i].WithProbability(probabilities[i]));
        return choices;
    }

    /// <summary>After commitment expires, only a substantially stronger option warrants a new plan.</summary>
    internal static bool ShouldReplan(List<ChoiceEstimate> choices, string goalId)
    {
        if (choices.Count == 0) return false;
        var current = choices.FirstOrDefault(c => c.AffordanceId == goalId)?.Utility ?? double.NegativeInfinity;
        return choices.Max(c => c.Utility) > current + 1.4;
    }

    /// <summary>Uses one draw from the resident's stream, or none if no activity is eligible.</summary>
    internal static SampledChoice? Sample(List<ChoiceEstimate> choices, SeededRandom random) =>
        choices.Count == 0 ? null : Select(choices, random.Next());

    /// <summary>Locates an observed draw before candidates are ranked or omitted from history.</summary>
    internal static SampledChoice Select(IReadOnlyList<ChoiceEstimate> choices, double draw)
    {
        var remaining = draw;
        var start = 0d;
        for (var i = 0; i < choices.Count; i++)
        {
            var choice = choices[i];
            // Preserve the original subtraction and tie rule. Comparing the draw to a
            // running sum instead can change the winner at a floating-point boundary.
            remaining -= choice.Probability;
            var last = i == choices.Count - 1;
            var end = last ? 1 : Math.Min(1, start + choice.Probability);
            if (remaining <= 0 || last) return new(choice, draw, start, end);
            start = end;
        }
        throw new ArgumentException("Sampling requires at least one candidate.", nameof(choices));
    }
}
