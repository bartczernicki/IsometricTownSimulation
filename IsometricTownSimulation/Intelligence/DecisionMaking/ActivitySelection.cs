namespace IsometricTownSimulation.Intelligence.DecisionMaking;

/// <summary>
/// Converts eligible activity scores into a probability distribution and samples the next goal.
/// Each world owns one selector. Inspecting or reconsidering choices consumes no random draws.
/// </summary>
internal sealed class ActivitySelection
{
    private double[] weights = new double[32];
    private ActivityScore[] scores = new ActivityScore[32];

    /// <summary>Maps the town's randomness setting to a positive softmax temperature.</summary>
    /// <param name="randomness">Randomness setting from zero to three.</param>
    /// <returns>Temperature controlling how strongly utility differences affect probabilities.</returns>
    internal static double Temperature(double randomness) => .12 + .75 * randomness;

    /// <summary>Reserves enough scratch space for the current evaluation, including any closed sites.</summary>
    /// <param name="capacity">Maximum number of candidate scores needed.</param>
    /// <returns>A writable slice of reusable storage, valid for the current evaluation.</returns>
    internal Span<ActivityScore> ScoreBuffer(int capacity)
    {
        if (capacity > scores.Length) scores = new ActivityScore[capacity * 2];
        return scores.AsSpan(0, capacity);
    }

    /// <summary>Assigns probabilities in candidate order, preserving the scores for the inspector.</summary>
    /// <param name="candidates">Scored destinations in the order used for sampling.</param>
    /// <param name="temperature">Positive, finite temperature. Higher values spread probability more evenly.</param>
    /// <returns>An independent list of choice estimates and their softmax probabilities.</returns>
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
    /// <param name="scores">Utilities for the resident's eligible activities, before probability assignment.</param>
    /// <param name="goalId">Destination key of the existing goal.</param>
    /// <returns>True if another score exceeds the current one by more than 1.4, or a missing goal has an alternative.</returns>
    internal static bool ShouldReplan(ReadOnlySpan<ActivityScore> scores, string goalId)
    {
        var current = double.NegativeInfinity;
        var best = double.NegativeInfinity;
        foreach (var score in scores)
        {
            if (score.AffordanceId == goalId) current = score.Utility;
            if (score.Utility > best) best = score.Utility;
        }
        return best > current + 1.4;
    }

    /// <summary>Uses one draw from the resident's stream, or none if no activity is eligible.</summary>
    /// <param name="choices">Eligible choices in sampling order with normalized probabilities.</param>
    /// <param name="random">Resident's random stream.</param>
    /// <returns>The sampled choice with its draw and interval, or <see langword="null"/> for an empty list.</returns>
    internal static SampledChoice? Sample(List<ChoiceEstimate> choices, SeededRandom random) =>
        choices.Count == 0 ? null : Select(choices, random.Next());

    /// <summary>Locates an observed draw before candidates are ranked or omitted from history.</summary>
    /// <param name="choices">Nonempty list of candidates in original sampling order.</param>
    /// <param name="draw">Uniform draw in [0, 1) to locate in the distribution.</param>
    /// <returns>The winning choice and interval. A draw on a shared boundary favors the earlier choice.</returns>
    /// <exception cref="ArgumentException">The candidate list is empty.</exception>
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
