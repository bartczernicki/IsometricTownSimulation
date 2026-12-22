using System.Text.Json.Nodes;
using IsometricTownSimulation;

internal static class DisputeChecks
{
    public static void Run()
    {
        var town = new TownSimulation(1946, true);
        var saved = JsonNode.Parse(town.ExportMemory())!;
        var resident = saved["residents"]![16]!;
        resident["discovered"]!.AsArray().Add("general");
        resident["goalId"] = "general";
        saved["affordances"]!.AsArray().Add(new JsonObject { ["id"] = "general", ["reservations"] = new JsonArray() });
        town.ImportMemory(saved.ToJsonString());
        if (town.ExportMemory().Contains("\"general\"")) throw new Exception("A retired store appointment survived reload");
        var seen = new HashSet<string>();
        var completed = new HashSet<string>();
        var calls = new HashSet<string>();
        var arguments = new HashSet<int>();
        var audience = new Dictionary<string, int>();
        town.Configure("speed", 4);
        town.Configure("eventFrequency", 1);
        town.Configure("people", 300);
        town.Configure("traffic", 80);
        for (int step = 0; step < 1440 && completed.Count == 0; step++)
        {
            var state = town.Advance(.25);
            foreach (var e in town.GetIncidents().Where(e => e.Kind == "fight"))
            {
                if (calls.Add(e.Id)) Console.WriteLine($"Fight at {state.Elapsed:F0}: {e.Title} at ({e.X:F1},{e.Z:F1})");
                var count = state.Neighbors.Count(n => n.Interaction?.Kind == "spectator" && n.Interaction.Id.StartsWith(e.Id + "/"));
                audience[e.Id] = Math.Max(audience.GetValueOrDefault(e.Id), count);
                if (e.Resolved && completed.Add(e.Id))
                {
                    if (e.Resolution != "Booked at the station for 4 hours.") throw new Exception($"Incomplete response: {e.Resolution}");
                    Console.WriteLine($"Outcome at {state.Elapsed:F0}: {e.Resolution}");
                }
            }
            foreach (var actor in state.Neighbors)
            {
                if (actor.Interaction?.Kind != "fight") continue;
                if (actor.Appearance?.Category == "child" || actor.Role == "officer") throw new Exception("Ineligible fighter");
                if (arguments.Add(actor.Id) && !town.Inspect($"person-{actor.Id}")!.RecentMemories!.Any(m => m.Contains("fight")))
                    throw new Exception("A fight needs a remembered grievance");
                seen.Add(actor.Interaction.Id);
            }
        }
        var snapshot = JsonNode.Parse(town.ExportMemory())!;
        var grievances = snapshot["residents"]!.AsArray().Sum(m => m!["memories"]!.AsArray().Count(e => (string?)e!["kind"] == "grievance"));
        Console.WriteLine($"{grievances} grievance memories, {seen.Count} scuffle poses, {completed.Count}/{calls.Count} calls completed.");
        Console.WriteLine("Peak onlookers per fight: " + string.Join(", ", audience.Values));
        if (arguments.Count < 2 || seen.Count < 2 || completed.Count == 0) throw new Exception("No naturally occurring fight and police response");
    }
}
