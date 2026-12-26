namespace IsometricTownSimulation.Intelligence.DecisionMaking;

// Slots are persisted by index. Append new routines at the end.
internal enum RoutineKind
{
    Morning, Evening, Work, Break, School, Dismissal, Garden, Lunch, Dinner, Standby
}

/// <summary>Decisions already made on this town day and coverage since tracking began.</summary>
public sealed class RoutineState
{
    private static readonly int Slots = Enum.GetValues<RoutineKind>().Length;
    public int Day { get; set; }
    public string?[] Choices { get; set; } = new string?[Slots];
    public bool MissedWork { get; set; }
    public bool MissedSchool { get; set; }
    public bool Partial { get; set; }
    public long FreeDraws { get; set; }
    public long Multiple { get; set; }
    public long RoutineDraws { get; set; }
    public long Rules { get; set; }
    public long Social { get; set; }
    public long Waits { get; set; }

    internal string? this[RoutineKind kind] => Choices[(int)kind];

    internal void NextDay()
    {
        Day++;
        if (this[RoutineKind.Work] is { } work) MissedWork = work == "absent";
        if (this[RoutineKind.School] is { } school) MissedSchool = school == "absent";
        Array.Clear(Choices);
    }

    internal RoutineState Copy()
    {
        var state = (RoutineState)MemberwiseClone();
        state.Choices = (string?[])Choices.Clone();
        return state;
    }

    internal bool IsValid(long sequence)
    {
        if (Day < 0 || Day == int.MaxValue || Choices?.Length != Slots ||
            FreeDraws < 0 || Multiple < 0 || Multiple > FreeDraws || RoutineDraws < 0 ||
            Social < 0 || Rules < 0 || Waits < 0 ||
            (decimal)FreeDraws + RoutineDraws + Social + Rules + Waits > sequence ||
            Choices.Count(c => c != null) > RoutineDraws) return false;
        for (var i = 0; i < Slots; i++)
            if (Choices[i] is { } value && !Allows((RoutineKind)i, value)) return false;
        return true;
    }

    internal static bool Allows(RoutineKind kind, string id) => kind switch
    {
        RoutineKind.Work or RoutineKind.School => id is "on-time" or "late" or "absent",
        RoutineKind.Morning => id is "breakfast" or "prepare" or "rest",
        RoutineKind.Evening => id is "read" or "radio" or "rest",
        RoutineKind.Break => id is "continue" or "eat" or "rest",
        RoutineKind.Dismissal => id is "play" or "home",
        RoutineKind.Garden => id is "garden" or "decline",
        RoutineKind.Lunch or RoutineKind.Dinner => id is "diner" or "cafe" or "decline",
        RoutineKind.Standby => id is "check" or "eat" or "rest",
        _ => false
    };
}
