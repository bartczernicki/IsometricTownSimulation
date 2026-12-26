using System.Text.Json.Serialization;

namespace IsometricTownSimulation;

/// <summary>A snapshot of the active population. Totals survive history trimming and save/load.</summary>
public sealed record DecisionCoverage(double Hour, double Elapsed, bool Partial, ResidentCoverage[] Residents);

public sealed record ResidentCoverage(int Id, string Name, string Occupation, long FreeDraws,
    long SingleOption, long Routines, long Rules, long Social, long Waits)
{
    [JsonIgnore] public long Choices => FreeDraws + Routines - SingleOption;
    [JsonIgnore] public long Total => FreeDraws + Routines + Rules + Social + Waits;
    [JsonIgnore] public bool RulesOnly => Rules != 0 && Rules == Total;
}

public sealed partial class TownSimulation
{
    internal DecisionCoverage Coverage()
    {
        var rows = new ResidentCoverage[Population];
        var partial = false;
        for (var i = 0; i < rows.Length; i++)
        {
            var person = Brain.Residents[i];
            var state = Brain.Routines(i);
            partial |= state.Partial;
            rows[i] = new(i, person.Name, person.Occupation, state.FreeDraws, state.FreeDraws - state.Multiple,
                state.RoutineDraws, state.Rules, state.Social, state.Waits);
        }
        return new(ClockHour, Elapsed, partial, rows);
    }
}
