using System.Text.Json.Nodes;
using IsometricTownSimulation.Intelligence.DecisionMaking;

namespace IsometricTownSimulation.Intelligence;

public sealed partial class IntelligenceWorld
{
    internal static void CheckRoutineModel()
    {
        // Keep every input fixed except the trait or condition under test.
        static DecisionTrace AttendanceTrace(double fatigue = 0, bool rain = false,
            bool missed = false, double hours = 1, double setting = .5)
        {
            var world = TraceWorld();
            world.Configure("randomness", setting);
            world.SetWeather(rain ? "rain" : "clear");
            world.minds[0].Needs = world.minds[0].Needs with { Fatigue = fatigue };
            world.Routines(0).MissedWork = missed;
            world.Attendance(0, false, 8, 16, hours);
            return world.GetDecisionHistory(0).Single().Selection!;
        }
        static ChoiceEstimate Option(DecisionTrace t, string id) => t.Candidates.Single(c => c.AffordanceId == id);
        static double Miss(DecisionTrace t) => Option(t, "absent").Probability;

        var regular = AttendanceTrace();
        RequireDecision(regular.CandidateCount == 3 && regular.Temperature == .495 &&
            regular.Candidates.All(c => c.Probability is > 0 and < 1), "Ordinary attendance has three weighted outcomes");
        RequireDecision(Miss(AttendanceTrace(fatigue: 1)) > Miss(regular) &&
            Miss(AttendanceTrace(rain: true)) > Miss(regular) && Miss(AttendanceTrace(missed: true)) < Miss(regular),
            "Fatigue and weather favor missing a shift, and a previous absence favors attendance");
        var far = AttendanceTrace(hours: 5);
        RequireDecision(Option(far, "on-time").UtilityBreakdown!.Value.TravelCost == -.3 &&
            Option(far, "late").UtilityBreakdown!.Value.TravelCost == -.3 &&
            Option(far, "absent").UtilityBreakdown!.Value.TravelCost == 0, "Travel points apply only to trips and are capped");
        RequireDecision(AttendanceTrace(setting: 0).Temperature == .12 &&
            AttendanceTrace(setting: 1).Temperature == .87 && far.RandomDraw == regular.RandomDraw,
            "Temperature follows town configuration and rescoring does not alter the uniform draw");

        var world = TraceWorld();
        var resident = world.minds[0];
        var stream = resident.Random.State;
        resident.Needs = new(.7, .6, .5, .4, .3, .7, .4);
        var before = resident.Needs;
        var first = world.AtHome(0, true);
        var after = resident.Needs;
        RequireDecision(after != before && world.AtHome(0, true) == first && resident.Needs == after &&
            resident.Random.State == stream && world.GetDecisionHistory(0).Count == 1,
            "A routine has a real effect, applied once without consuming a free-choice draw");
        var saved = world.ExportMemory();
        var record = world.GetDecisionHistory(0).Single();
        var draw = record.RoutineDraw!;
        var rival = draw.Trace.Candidates.First(c => c.AffordanceId != draw.Trace.SelectedAffordanceId);
        RequireDecision(draw.Valid(record) &&
            !(draw with { Trace = draw.Trace with { SelectedAffordanceId = rival.AffordanceId } }).Valid(record) &&
            !(draw with { Trace = draw.Trace with { Temperature = .12 } }).Valid(record),
            "A different winner or temperature invalidates the explanation");

        void Reject(Action<JsonNode> damage)
        {
            var data = JsonNode.Parse(saved)!;
            damage(data["residents"]![0]!);
            try { world.ImportMemory(data.ToJsonString()); }
            catch (InvalidDataException)
            {
                RequireDecision(saved == world.ExportMemory(), "A rejected routine save must leave the town untouched");
                return;
            }
            throw new InvalidOperationException("Invalid routine evidence was accepted.");
        }
        Reject(row => row["routines"]!["multiple"] = 100);
        Reject(row => row["routines"]!["choices"]![0] = "absent");
        Reject(row => row["decisions"]![0]!["routineDraw"]!["trace"]!["drawRank"] = 17);
        Reject(row => row["decisions"]![0]!["routineDraw"]!["trace"]!["candidates"]![0]!["utility"] = -20);

        world.NextRoutineDay();
        world.AtHome(0, true);
        RequireDecision(world.Routines(0).RoutineDraws == 2 &&
            world.GetDecisionHistory(0)[0].Selection!.RandomDraw != draw.Trace.RandomDraw,
            "The next natural day gets a fresh decision");
    }
}
