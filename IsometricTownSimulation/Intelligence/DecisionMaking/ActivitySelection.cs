namespace IsometricTownSimulation.Intelligence.DecisionMaking;

/// <summary>
/// Converts eligible activity scores into a probability distribution and samples the next goal.
/// Each world owns one selector. Inspecting or reconsidering choices consumes no random draws.
/// </summary>
internal sealed class ActivitySelection
{
    private double[] weights = new double[32];

    /// <summary>Assigns probabilities in candidate order, preserving the scores for the inspector.</summary>
    internal void AssignProbabilities(List<ChoiceEstimate> choices, double randomness)
    {
        // Only the numeric buffer is reused. Decision history can retain the choice records.
        if (choices.Count > weights.Length) weights = new double[choices.Count * 2];
        var probabilities = weights.AsSpan(0, choices.Count);
        for (var i = 0; i < choices.Count; i++) probabilities[i] = choices[i].Utility;
        DecisionPolicy.SoftmaxInPlace(probabilities, .12 + .75 * randomness);
        for (var i = 0; i < choices.Count; i++)
            choices[i] = choices[i] with { Probability = probabilities[i] };
    }

    /// <summary>After commitment expires, only a substantially stronger option warrants a new plan.</summary>
    internal static bool ShouldReplan(List<ChoiceEstimate> choices, string goalId)
    {
        if (choices.Count == 0) return false;
        var current = choices.FirstOrDefault(c => c.AffordanceId == goalId)?.Utility ?? double.NegativeInfinity;
        return choices.Max(c => c.Utility) > current + 1.4;
    }

    /// <summary>Uses one draw from the resident's stream, or none if no activity is eligible.</summary>
    internal static ChoiceEstimate? Sample(List<ChoiceEstimate> choices, SeededRandom random)
    {
        if (choices.Count == 0) return null;
        var remaining = random.Next();
        foreach (var choice in choices)
        {
            remaining -= choice.Probability;
            if (remaining <= 0) return choice;
        }
        // Rounding can leave a small remainder after the final candidate.
        return choices[^1];
    }
}
