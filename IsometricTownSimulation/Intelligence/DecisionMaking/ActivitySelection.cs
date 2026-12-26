namespace IsometricTownSimulation.Intelligence.DecisionMaking;

/// <summary>
/// Converts eligible activity scores into a probability distribution and samples the next goal.
/// Each world owns one selector. Inspecting or reconsidering choices consumes no random draws.
/// </summary>
internal sealed class ActivitySelection
{
    private double[] weights = new double[32];
    private ActivityScore[] scores = new ActivityScore[32];

    internal const double MinimumTemperature = .12;
    internal const double TemperatureScale = .75;

    /// <summary>Maps the town's randomness setting to a positive softmax temperature.</summary>
    /// <param name="randomness">Randomness setting from zero to three.</param>
    /// <returns>Temperature controlling how strongly utility differences affect probabilities.</returns>
    internal static double Temperature(double randomness) => MinimumTemperature + TemperatureScale * randomness;

    /// <summary>Reserves enough scratch space for the current evaluation, including any closed sites.</summary>
    /// <param name="capacity">Maximum number of candidate scores needed.</param>
    /// <returns>A writable slice of reusable storage, valid for the current evaluation.</returns>
    internal Span<ActivityScore> ScoreBuffer(int capacity)
    {
        if (capacity > scores.Length) scores = new ActivityScore[capacity * 2];
        return scores.AsSpan(0, capacity);
    }

    /// <summary>Assigns probabilities in candidate order, preserving the scores for the inspector.</summary>
    /// <param name="candidates">Scored destinations in stable evaluation order.</param>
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

    /// <summary>Rank most likely first. Stable site IDs break exact probability ties.</summary>
    internal static int CompareForDraw(ChoiceEstimate left, ChoiceEstimate right)
    {
        var order = right.Probability.CompareTo(left.Probability);
        return order != 0 ? order : StringComparer.Ordinal.Compare(left.AffordanceId, right.AffordanceId);
    }

    // Sampling and the recorded graph must accumulate the same unrounded endpoints.
    internal static double RangeEnd(double start, double probability, bool last) =>
        last ? 1 : Math.Min(1, start + probability);

    /// <summary>Uses one draw from the resident's stream, or none if no activity is eligible.</summary>
    /// <param name="choices">Eligible choices, reordered in place for sampling and retention.</param>
    /// <param name="random">Resident's random stream.</param>
    /// <returns>The sampled choice with its draw and interval, or <see langword="null"/> for an empty list.</returns>
    internal static SampledChoice? Sample(List<ChoiceEstimate> choices, SeededRandom random) =>
        choices.Count == 0 ? null : Select(choices, random.Next());

    /// <summary>Ranks the complete distribution and finds the first section containing the draw.</summary>
    /// <param name="choices">Nonempty list to put in descending probability order in place.</param>
    /// <param name="draw">Uniform draw in [0, 1) to locate in the distribution.</param>
    /// <returns>The winning choice and interval. A draw on a shared boundary favors the earlier choice.</returns>
    /// <exception cref="ArgumentException">The candidate list is empty.</exception>
    internal static SampledChoice Select(List<ChoiceEstimate> choices, double draw)
    {
        choices.Sort(CompareForDraw);
        var start = 0d;
        for (var i = 0; i < choices.Count; i++)
        {
            var choice = choices[i];
            var end = RangeEnd(start, choice.Probability, i == choices.Count - 1);
            if (draw <= end) return new(choice, draw, start, end, i + 1);
            start = end;
        }
        throw new ArgumentException("Sampling requires at least one candidate.", nameof(choices));
    }
}
