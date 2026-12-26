using IsometricTownSimulation.Intelligence.DecisionMaking;

namespace IsometricTownSimulation.Intelligence;

public sealed partial class IntelligenceWorld
{
    /// <summary>
    /// Returns two recent steps and the active plan for a selected resident.
    /// Expanding the graph requests the complete retained evidence.
    /// </summary>
    /// <param name="id">ID of the selected resident.</param>
    /// <returns>The resident's story, up to two recent decisions and a conditional forecast.</returns>
    internal InspectorReport InspectGraph(int id)
    {
        var m = GetMind(id);
        static DecisionRecord Compact(DecisionRecord d)
        {
            if (d.Selection is not { } trace) return d;
            var winner = trace.SelectedCandidate with { UtilityBreakdown = null, Reason = "" };
            var summary = trace with
            {
                Candidates = [winner], OtherProbability = Math.Max(0, 1 - winner.Probability)
            };
            return d.RoutineDraw is null ? d with { ProbabilisticTrace = summary } : d with { RoutineDraw = new(summary) };
        }
        var history = m.Decisions.History.Read(m.Memory.SampledDecisions(), e => SampleRecord(id, e),
            Commitment(m), limit: 2).Select(Compact).ToArray();
        var current = history.FirstOrDefault(d => d.Outcome == DecisionOutcome.Pending);
        if (current is null && GetCurrentDecision(id) is { } earlier) current = Compact(earlier);
        return Inspect(id, false) with
        {
            DecisionHistory = history,
            CurrentDecision = current,
            Forecast = Forecast(m, current)
        };
    }
}
