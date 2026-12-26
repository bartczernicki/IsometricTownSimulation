using IsometricTownSimulation.Intelligence.DecisionMaking;

namespace IsometricTownSimulation.Intelligence;

public sealed partial class IntelligenceWorld
{
    private readonly record struct Option(string Id, string Name, string Reason, UtilityBreakdown Points,
        NeedDelta? Effect = null);

    internal RoutineState Routines(int id) => minds[id].Decisions.Routines;

    // Only natural midnight starts a new set of decisions. A clock edit reuses today's answers.
    internal void NextRoutineDay()
    {
        foreach (var mind in minds) mind.Decisions.Routines.NextDay();
    }

    private string Pick(int id, RoutineKind kind, DecisionTrigger trigger, string? place,
        params ReadOnlySpan<Option> options)
    {
        var mind = minds[id];
        var state = mind.Decisions.Routines;
        if (state[kind] is { } answer) return answer;
        var temperature = ActivitySelection.Temperature(randomness);
        Span<double> probabilities = stackalloc double[options.Length];
        for (var i = 0; i < options.Length; i++) probabilities[i] = options[i].Points.Total;
        DecisionPolicy.SoftmaxInPlace(probabilities, temperature);

        var choices = new List<ChoiceEstimate>(options.Length);
        for (var i = 0; i < options.Length; i++)
        {
            var o = options[i];
            choices.Add(new(o.Id, o.Id, o.Points.Total, probabilities[i], o.Reason)
                { DisplayName = o.Name, UtilityBreakdown = o.Points });
        }
        // Keep the draw independent of how often the scheduler polls or in which order it sees residents.
        var key = SeededRandom.Derive(seed, id) ^ 0xA15B3F6C2849D700UL ^ ((ulong)state.Day << 8) ^ (byte)kind;
        var sample = ActivitySelection.Select(choices, SeededRandom.Uniform(key));
        var winner = sample.Choice;
        var trace = new DecisionTrace(++decisionSequence, id, now, DecisionSource.Routine,
            choices, choices.Count, temperature, sample.RandomDraw, sample.IntervalStart, sample.IntervalEnd,
            winner.AffordanceId, 0, DecisionOutcome.Completed, now, winner.Reason) { DrawRank = sample.DrawRank };
        mind.Decisions.RecordRoutine(new(trace.DecisionId, id, now, DecisionType.RoutineChoice, winner.DisplayName!,
            null, place, trigger, Outcome: trace.Outcome, OutcomeTime: now, OutcomeReason: winner.Reason)
            { RoutineDraw = new(trace), Priority = DecisionPriority.Flexible });
        state.Choices[(int)kind] = winner.AffordanceId;
        foreach (var option in options)
            if (option.Id == winner.AffordanceId && option.Effect is { } benefit) Satisfy(mind, benefit);
        return winner.AffordanceId;
    }

    internal const double LateHours = .5;
    internal const double AttendanceTravelCost = .15;
    internal const double AttendanceTravelLimit = 2;

    internal string Attendance(int id, bool school, double start, double end, double travelHours)
    {
        var kind = school ? RoutineKind.School : RoutineKind.Work;
        var state = Routines(id);
        if (state[kind] is { } answer) return answer;
        var m = minds[id];
        var p = m.Identity.Personality;
        var n = m.Needs;
        var missed = school ? state.MissedSchool : state.MissedWork;
        var weather = EffectiveRain ? .18 : 0;
        var cost = Math.Clamp(travelHours, 0, AttendanceTravelLimit) * AttendanceTravelCost;
        var obligation = .45 * n.WorkObligation + (missed ? .45 : 0);
        var destination = school ? "Kamila Elementary" : m.Identity.Workplace.Name;
        return Pick(id, kind, new(school ? "School attendance" : "Work attendance",
            $"Punctuality and obligation favor leaving on time for {destination}. Fatigue and bad weather favor a slower start." +
            (missed ? " Missing the last session adds 0.45 points for attending." : ""),
            start, end, Eligibility: school ? "A pupil is available and the school has a free desk." :
                "The commuter has an ordinary shift and an available vehicle. Essential staff follow their roster."),
            destination,
            new("on-time", "Leave on time", "Aim for the usual start time. A previous commitment or traffic can still delay arrival.",
                new() { Schedule = 1.28, WorkObligation = obligation, Personality = .68 * p.Punctuality + .36 * p.Conscientiousness,
                    Fatigue = -.44 * n.Fatigue, Weather = -weather, TravelCost = -cost }),
            new("late", "Leave 30 minutes late", "Set departure half an hour after the usual time. The usual finish time still applies.",
                new() { Schedule = .41, WorkObligation = obligation, Personality = .32 * (1 - p.Punctuality),
                    Fatigue = .50 * n.Fatigue, TravelCost = -cost }),
            new("absent", school ? "Miss class today" : "Miss the shift", "Skip this session and leave time for other activities.",
                new() { Personality = -.38 * p.Conscientiousness, Fatigue = .72 * n.Fatigue, Weather = weather, Comfort = .2 * n.Comfort }));
    }

    internal bool AfterSchool(int id)
    {
        var m = minds[id];
        return Pick(id, RoutineKind.Dismissal, new("After school",
            "Choose where to go after leaving class.", 16, 18,
            Eligibility: "Dismissed from school in dry weather. In rain everyone goes home."), null,
            new("play", "Visit the playground", "Walk to Iza’s Playground after class.",
                new() { Stimulation = m.Needs.Stimulation, Social = .65 * m.Needs.Social,
                    Personality = .52 * m.Identity.Personality.Extraversion }),
            new("home", "Go straight home", "Walk directly home from school.",
                new() { Fatigue = 1.1 * m.Needs.Fatigue, Comfort = m.Needs.Comfort,
                    Personality = .42 * m.Identity.Personality.Habit })) == "play";
    }

    internal bool AcceptGarden(int id)
    {
        var m = minds[id];
        return Pick(id, RoutineKind.Garden, new("Garden invitation",
            "The victory garden needs a volunteer to tend a vegetable row.", 9.5, 11,
            Eligibility: "An available adult is within 48 map units of a free row in dry weather."), "Victory garden",
            new("garden", "Help in the garden", "Accept the invitation and walk to the garden.",
                new() { Personality = .95 * m.Identity.Personality.Generosity, Assistance = .4, Stimulation = .65 * m.Needs.Stimulation }),
            new("decline", "Pass on gardening", "Leave the row for another volunteer.",
                new() { WorkObligation = .68 * m.Needs.WorkObligation, Fatigue = .92 * m.Needs.Fatigue, Hunger = .48 * m.Needs.Hunger })) == "garden";
    }

    internal string? MealInvitation(int id, bool dinner, bool wet)
    {
        var m = minds[id];
        var inside = Eligible(m, byAffordance["diner"]);
        var patio = !wet && Eligible(m, byAffordance["cafe"]);
        if (!inside && !patio) return null;
        var hour = dinner ? 18 : 12;
        var kind = dinner ? RoutineKind.Dinner : RoutineKind.Lunch;
        var trigger = new DecisionTrigger(dinner ? "Dinner invitation" : "Lunch invitation",
            "Choose an available seat or decline the invitation.", hour, hour + 1,
            Eligibility: "Available adult invited during meal service. " +
                (wet ? "Rain closes the patio." : !patio ? "No patio seat is available." :
                    !inside ? "No indoor seat is available." : "Indoor and patio seats are available."));
        var diner = new Option("diner", "Eat inside", "Head inside Zofia’s Diner.",
            new() { Hunger = 1.32 * m.Needs.Hunger, Comfort = .55 * m.Needs.Comfort,
                Personality = .46 * m.Identity.Personality.Habit, Weather = wet ? .42 : 0 });
        var cafe = new Option("cafe", "Eat on the patio", "Head to an outdoor table at Zofia’s.",
            new() { Hunger = 1.32 * m.Needs.Hunger, Social = .66 * m.Needs.Social,
                Personality = .58 * m.Identity.Personality.Extraversion });
        var decline = new Option("decline", "Decline the invitation", "Keep the current plan and leave the table free.",
            new() { WorkObligation = .86 * m.Needs.WorkObligation, Fatigue = .45 * m.Needs.Fatigue, Schedule = .23 });
        return inside && patio ? Pick(id, kind, trigger, "Zofia’s Diner", diner, cafe, decline) :
            Pick(id, kind, trigger, "Zofia’s Diner", inside ? diner : cafe, decline);
    }

    internal string AtHome(int id, bool morning)
    {
        var kind = morning ? RoutineKind.Morning : RoutineKind.Evening;
        if (Routines(id)[kind] is { } answer) return answer;
        var m = minds[id];
        var p = m.Identity.Personality;
        var n = m.Needs;
        var trigger = new DecisionTrigger(morning ? "Morning at home" : "Evening at home",
            morning ? "Choose how to start the day before leaving home." : "Choose how to wind down before bed.",
            Eligibility: "Awake and inside the home. These activities fit before the next scheduled departure or bedtime.");
        var rest = new Option("rest", "Rest quietly", "Resting eases fatigue and improves comfort.",
            new() { Fatigue = 1.4 * n.Fatigue, Comfort = .65 * n.Comfort, Personality = .25 * (1 - p.Extraversion) },
            new(Fatigue: -.16, Comfort: -.09));
        if (morning)
            return Pick(id, kind, trigger, m.Identity.Home.Name,
                new("breakfast", "Eat a full breakfast", "A full breakfast relieves more hunger than a quick bite before leaving.",
                    new() { Hunger = 1.65 * n.Hunger, Personality = .45 * p.Habit }, new(Hunger: -.32)),
                new("prepare", "Get ready early", "Getting organized eases the pressure of the morning routine.",
                    new() { WorkObligation = n.WorkObligation, Personality = .65 * p.Punctuality, Schedule = .12 },
                    new(WorkObligation: -.12, Comfort: -.06)), rest);
        return Pick(id, kind, trigger, m.Identity.Home.Name,
            new("read", "Read by the window", "Reading satisfies curiosity and the need for stimulation.",
                new() { Stimulation = 1.2 * n.Stimulation, Personality = .72 * p.Curiosity }, new(Stimulation: -.25)),
            new("radio", "Listen to the radio", "A radio program adds variety and makes the evening more comfortable.",
                new() { Stimulation = .68 * n.Stimulation, Comfort = .5 * n.Comfort, Personality = .65 * p.Openness },
                new(Stimulation: -.14, Comfort: -.14)), rest);
    }

    internal string BreakChoice(int id, bool standby)
    {
        var kind = standby ? RoutineKind.Standby : RoutineKind.Break;
        if (Routines(id)[kind] is { } answer) return answer;
        var m = minds[id];
        var n = m.Needs;
        var p = m.Identity.Personality;
        return Pick(id, kind, new(standby ? "On call" : "Work break",
            standby ? "Choose how to spend quiet time while remaining available for a tow." :
                "Choose how to spend the next few minutes at work without leaving the workplace.",
            Eligibility: standby ? "The tow truck is available and no recovery is in progress." :
                "At the workplace, halfway through an ordinary shift."),
            standby ? "Tow stand" : m.Identity.Workplace.Name,
            new(standby ? "check" : "continue", standby ? "Check the equipment" : "Keep working",
                standby ? "Checking the equipment improves readiness." : "Continuing work reduces the remaining work pressure.",
                new() { Personality = .6 * p.Conscientiousness, WorkObligation = n.WorkObligation, Schedule = .12 },
                standby ? new(Safety: -.16, WorkObligation: -.12) : new(WorkObligation: -.2)),
            new("eat", "Eat a packed lunch", "A packed lunch reduces hunger without a trip to the diner.",
                new() { Hunger = 1.55 * n.Hunger, Personality = .25 * p.Habit }, new(Hunger: -.42)),
            new("rest", "Take a short rest", "A quiet break reduces fatigue.",
                new() { Fatigue = 1.55 * n.Fatigue, Comfort = .48 * n.Comfort }, new(Fatigue: -.22)));
    }
}
