namespace IsometricTownSimulation.Intelligence.Planning;

/// <summary>
/// Uses uniform-cost search to find the least expensive sequence of actions that
/// completes a resident's goal. A repair can require a detour to collect tools.
/// </summary>
internal static class GoapPlanner
{
    /// <summary>
    /// Searches action costs for a sequence that reaches the goal and satisfies its prerequisites.
    /// </summary>
    /// <param name="goal">Final destination and activity to complete.</param>
    /// <param name="supply">Location where the resident can acquire tools.</param>
    /// <param name="tools">Whether the resident already has the tools needed for assistance.</param>
    /// <param name="expanded">Receives the number of search states processed, including the completed state if reached.</param>
    /// <returns>The least-cost action sequence, or an empty list if no sequence reaches completion.</returns>
    public static List<PlannedAction> Plan(SemanticAffordance goal, SemanticAffordance supply, bool tools, out int expanded)
    {
        var requiredTools = goal.Activity == "assist" ? Facts.Tools : Facts.None;
        Operator[] actions =
        [
            new("Navigate supply", supply.Id, Facts.None, Facts.AtSupply, Facts.AtGoal, 1.2),
            new("Acquire tools", supply.Id, Facts.AtSupply, Facts.Tools, Facts.None, .7),
            new("Navigate goal", goal.Id, requiredTools, Facts.AtGoal, Facts.AtSupply, 1),
            new("Perform " + goal.Activity, goal.Id, Facts.AtGoal | requiredTools, Facts.Complete, Facts.None, 1)
        ];
        var queue = new PriorityQueue<SearchNode, double>();
        var start = tools ? Facts.Tools : Facts.None;
        queue.Enqueue(new(start, 0, []), 0);
        var best = new Dictionary<Facts, double> { [start] = 0 };
        expanded = 0;
        while (queue.TryDequeue(out var node, out _))
        {
            if (node.Cost > best[node.State]) continue;
            expanded++;
            if (node.State.HasFlag(Facts.Complete))
                return node.Path.Select(a => new PlannedAction(a.Name, a.Target, a.Requires.ToString(), a.Adds.ToString())).ToList();
            foreach (var action in actions)
            {
                if ((node.State & action.Requires) != action.Requires) continue;
                var next = (node.State & ~action.Removes) | action.Adds;
                var cost = node.Cost + action.Cost;
                if (next == node.State || best.TryGetValue(next, out var previous) && previous <= cost) continue;
                best[next] = cost;
                queue.Enqueue(new(next, cost, [.. node.Path, action]), cost);
            }
        }
        return [];
    }
}
