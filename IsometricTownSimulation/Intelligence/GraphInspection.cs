using IsometricTownSimulation.Intelligence.DecisionMaking;

namespace IsometricTownSimulation.Intelligence;

public sealed partial class IntelligenceWorld
{
    /// <summary>
    /// Returns a lightweight update for a selected resident. Only two steps and their winners
    /// cross the worker boundary. Expanding the graph requests the complete retained evidence.
    /// </summary>
    /// <param name="id">ID of the selected resident.</param>
    /// <returns>The resident's story, up to two recent decisions and a conditional forecast.</returns>
    internal InspectorReport InspectGraph(int id)
    {
        var m = GetMind(id);
        var sampled = m.Memory.SampledDecisions().Take(2).Select(e => SampleRecord(id, e));
        var history = m.Decisions.History.Read(sampled, Commitment(m)).Take(2).Select(d =>
        {
            if (d.ProbabilisticTrace is not { } trace) return d;
            var winner = trace.SelectedCandidate with { UtilityBreakdown = null, Reason = "" };
            return d with { ProbabilisticTrace = trace with
            {
                Candidates = [winner], OtherProbability = Math.Max(0, 1 - winner.Probability)
            }};
        }).ToArray();
        return Inspect(id, false) with
        {
            DecisionHistory = history,
            Forecast = Forecast(m, history.FirstOrDefault(d => d.Outcome == DecisionOutcome.Pending))
        };
    }
}
