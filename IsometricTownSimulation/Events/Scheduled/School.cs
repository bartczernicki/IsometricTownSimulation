using IsometricTownSimulation.Activities;
using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Residents;

namespace IsometricTownSimulation.Events.Scheduled;

/// <summary>
/// Schedules the morning walk to Kamila Elementary, classroom attendance
/// and the 4 PM dismissal. Escorts meet pupils along the way, and children
/// leave in stages for home or the playground after school.
/// </summary>
internal sealed class School(TownSimulation town)
{
    /// <summary>
    /// Fills vacant desks, pairs pupils with escorts and schedules recess and dismissal.
    /// Rebuilds the morning walk if the clock returns to the start of school.
    /// </summary>
    /// <param name="brain">The controller that releases previous assignments and reserves play activities.</param>
    /// <param name="h">The current town time in fractional hours on the 24-hour clock.</param>
    /// <param name="wet">Whether rain prevents outdoor recess.</param>
    /// <param name="skipped">Whether a clock jump may have skipped part of the journey.</param>
    internal void Plan(IntelligenceWorld brain, double h, bool wet, bool skipped)
    {
        var startClass = town.Program.Enter("classes", h >= 7 && h < 16);
        var schoolWalk = town.Program.Enter("schoolrun", h >= 7 && h < 8.5);
        var beforeLateDeparture = skipped && h is >= 7 and < 7 + IntelligenceWorld.LateHours &&
            town.Schedule.Duties.Values.Any(d => d.Kind == "pupil" && brain.Routines(d.Actor)[RoutineKind.School] == "late");
        // Scrubbing back from the afternoon stays within class hours.
        // Start a fresh walk with escorts even if today's pupils were already inside.
        if (schoolWalk && !startClass || beforeLateDeparture)
        {
            foreach (var pupil in town.Schedule.Duties.Values.Where(d => d.Kind is "pupil" or "escort" or "recess").ToArray())
            {
                brain.ReleaseDuty(pupil.Actor, pupil, DecisionOutcome.Interrupted, "The clock returned to the start of the school day.");
                town.Schedule.RemoveDuty(pupil.Actor);
            }
        }
        if (h is >= 7 and < 16)
        {
            // A late riser, a pupil in a crossing or one just added by the
            // population slider gets the next free desk, never a second one.
            Span<bool> filled = stackalloc bool[24];
            filled.Clear();
            var free = filled.Length;
            foreach (var pupil in town.Schedule.Duties.Values)
            {
                if (pupil.Kind == "leaving") Recess.ReturnToClass(pupil);
                if (pupil.Kind is not ("pupil" or "recess")) continue;
                filled[pupil.Slot] = true;
                free--;
            }
            // Hold one desk for each late departure until the morning walk ends.
            // Today's recorded answer survives clock edits, so no second reservation
            // list needs saving, and a child can finish a crossing before leaving.
            Span<int> due = stackalloc int[filled.Length];
            var ready = 0;
            if (h < 8.5)
                for (var id = 0; id < town.Population && ready < free; id++)
                {
                    if (brain.Routines(id)[RoutineKind.School] != "late" ||
                        town.Schedule.Duties.GetValueOrDefault(id)?.Kind is "pupil" or "recess" ||
                        brain.Residents[id] is not { Role: not "newsboy", Appearance.Category: "child" }) continue;
                    if (h < 7 + IntelligenceWorld.LateHours || !town.Schedule.CanBook(town.Resident(id), mandatory: true, scheduled: true))
                        free--;
                    else due[ready++] = id;
                }
            for (int i = 0; i < filled.Length && free > 0; i++)
            {
                if (filled[i]) continue;
                var leader = i is 1 or 3
                    ? town.Schedule.Duties.Values.FirstOrDefault(g => g.Kind == "escort" && g.Slot == i - 1)
                    : null;
                var child = ready > 0 ? town.Resident(due[--ready]) :
                    InvitePupil(brain, leader?.Meeting ?? DailySchedule.SchoolGate, h, ref free);
                if (child is null) break;
                free--;
                var d = town.Schedule.Book(child, "pupil", "school", DailySchedule.SchoolGate, DecisionType.ScheduledObligation,
                    new("School day", "Attend Saturday classes at Kamila Elementary.", 7, 16,
                        Eligibility: "Pupil with an available desk"), Math.PI, i)!;
                if (i is 0 or 2 && h < 8.5 && !town.Schedule.Duties.Values.Any(g => g.Kind == "escort" && g.Slot == i))
                {
                    var adult = town.Schedule.NearbyResident(child.Position);
                    if (adult != null)
                    {
                        var guide = town.Schedule.Book(adult, "escort", "school",
                            DailySchedule.SchoolGate + new Point(i == 0 ? -1.6 : 1.6, .45), DecisionType.AssignedActivity,
                            new("School escort", "Walk children to summer classes.", 7, 9.5,
                                Eligibility: "Available adult near a pupil"), Math.PI, i)!;
                        // Assemble at a shared pavement node before starting the school walk.
                        guide.Meeting = Enumerable.Range(0, town.StreetCornerCount).Select(town.WalkPosition)
                            .MinBy(p => p.Distance(child.Position) + p.Distance(adult.Position) +
                                .35 * p.Distance(DailySchedule.SchoolGate));
                        d.Guide = guide.Actor;
                    }
                }
                if (leader is not null) d.Guide = leader.Actor;
            }
        }
        town.Scheduled.Recess.Plan(brain, h, wet, skipped);
        if (skipped && h is >= 8.5 and < 16)
        {
            // Recess has already claimed children who should be out playing. Everyone
            // else in class has had time to reach a desk, except for live crossings.
            var door = town.WalkDetours.NearestWalkNode(DailySchedule.SchoolGate);
            foreach (var pupil in town.Schedule.Duties.Values)
            {
                if (pupil.Kind != "pupil" || !town.Schedule.StillExpected(pupil)) continue;
                var n = town.Resident(pupil.Actor);
                if (n.Crossing || n.VehicleId.HasValue) continue;
                if (n.Node != door || n.VisitStage != "inside") town.Homes.ArriveDuringClockJump(n, door);
                pupil.Guide = -1;
                pupil.Inside = true;
                pupil.Target = DailySchedule.SchoolGate;
                if (pupil.Arrived < 0) pupil.Arrived = town.Elapsed;
            }
        }
        if (town.Program.Enter("pickup", h >= 16 - town.Schedule.TravelLead(45) && h < 16.5))
        {
            for (int i = 0; i < 2; i++)
                town.Schedule.Book(town.Schedule.NearbyResident(DailySchedule.SchoolGate), "pickup", "school",
                    DailySchedule.SchoolGate + new Point(i == 0 ? -2.5 : 2.5, .76), DecisionType.AssignedActivity,
                    new("School pickup", "Meet pupils at dismissal.", 16, 17,
                        Eligibility: "Available adult near school"), i == 0 ? Math.PI / 2 : -Math.PI / 2, i);
        }
        if (town.Program.Enter("dismissal", h >= 16 && h < 16.5))
        {
            var count = 0;
            foreach (var pupil in town.Schedule.Duties.Values.Where(d => d.Kind is "pupil" or "recess"))
            {
                if (pupil.Kind == "recess") brain.EndRecess(pupil.Actor);
                pupil.Kind = "leaving";
                pupil.Arrived = -1;
                pupil.Slot = count++;
                pupil.Started = town.Elapsed;
                pupil.Guide = -1;
                pupil.Target = GatePosition(pupil.Slot);
                pupil.Inside = town.Resident(pupil.Actor).VisitStage == "inside";
            }
            // A direct clock jump has no earlier attendance to replay. Use real
            // pupils at the gate or nearby for the walk home.
            for (; count < 5; count++)
                town.Schedule.Book(town.Schedule.NearbyResident(DailySchedule.SchoolGate, true, invitation: RoutineKind.School), "leaving", "school", GatePosition(count),
                    DecisionType.AssignedActivity, new("School dismissal", "Leave school with the other pupils.", 16, 17.5,
                        Eligibility: "Pupil near the school gate"), slot: count);
        }
    }

    // Each absence rules out one resident for the rest of the day. Limit the
    // search to one invitation per resident even during a schedule rebuild.
    private Resident? InvitePupil(IntelligenceWorld brain, Point meeting, double h, ref int free)
    {
        for (var attempt = 0; attempt < town.Population && free > 0; attempt++)
        {
            var child = town.Schedule.NearbyResident(meeting, true, mandatory: true,
                invitation: RoutineKind.School, lateSeatsReserved: h < 8.5);
            if (child is null) break;
            var walk = child.Position.Distance(DailySchedule.SchoolGate) / child.BriskPace * TownSimulation.TownHoursPerSecond;
            var answer = brain.Attendance(child.Id, true, 7, 16, walk);
            if (answer == "absent") continue;
            if (answer != "late" || h >= 7 + IntelligenceWorld.LateHours) return child;
            // Reserve capacity at the back of the class so the first pupils can still meet escorts.
            free--;
        }
        return null;
    }

    // Spread even a full class along the frontage, two rows deep. A queue
    // extending out from the door would place the back rows in the road.
    private static Point GatePosition(int slot) =>
        DailySchedule.SchoolGate + new Point((slot % 12 - 5.5) * .86, .13 + (slot / 12) * .6);

    /// <summary>
    /// Routes an escort and pupils to their meeting point, then toward school
    /// once the group assembles or the wait expires.
    /// </summary>
    /// <param name="d">The escort or pupil appointment whose target may change.</param>
    /// <param name="n">The assigned walker. The meeting check currently uses appointment IDs instead.</param>
    /// <param name="h">The current town time in fractional hours on the 24-hour clock.</param>
    internal void SchoolWalk(Appointment d, Resident n, double h)
    {
        var adult = d.Kind == "escort" ? d : town.Schedule.Duties.GetValueOrDefault(d.Guide);
        if (adult?.Meeting is Point meet && (town.Elapsed - adult.Started >= 22 ||
            town.Resident(adult.Actor).Position.Distance(meet) < 1.1 &&
            town.Schedule.Duties.Values.All(child => child.Guide != adult.Actor ||
                town.Resident(child.Actor).Position.Distance(meet) < 1.5)))
            adult.Meeting = null;
        var next = adult?.Meeting ?? (d.Kind == "escort"
            ? DailySchedule.SchoolGate + new Point(d.Slot == 0 ? -2.25 : 2.25, .7)
            : h < 8 ? GatePosition(d.Slot) : DailySchedule.SchoolGate);
        if (next != d.Target)
        {
            d.Target = next;
            d.Arrived = -1;
        }
    }

    /// <summary>
    /// Slows a walker who has pulled ahead of a nearby companion on the way to school.
    /// </summary>
    /// <param name="n">The pupil or escort taking the step.</param>
    /// <param name="dt">The duration of this step in simulation seconds.</param>
    /// <returns>The time to use for walking, reduced to 48 percent when waiting for a companion.</returns>
    internal double GroupStep(Resident n, double dt)
    {
        if (!town.Schedule.Duties.TryGetValue(n.Id, out var d) || d.Kind is not ("pupil" or "escort")) return dt;
        var adult = d.Kind == "escort" ? d : town.Schedule.Duties.GetValueOrDefault(d.Guide);
        if (adult == null || adult.Meeting.HasValue) return dt;
        // The leading walker slows for the rest of the party. Nobody waits in a crossing.
        var own = n.Position.Distance(DailySchedule.SchoolGate);
        foreach (var other in town.Schedule.Duties.Values)
        {
            if (other.Actor == n.Id || other.Actor != adult.Actor && other.Guide != adult.Actor) continue;
            var companion = town.Resident(other.Actor);
            if (companion.Position.Distance(DailySchedule.SchoolGate) - own > 1.5 && n.Position.Distance(companion.Position) < 8)
                return dt * .48;
        }
        return dt;
    }

    /// <summary>
    /// Guides escorts and pupils through drop-off, attendance and staggered dismissal,
    /// then sends children home or to the playground.
    /// </summary>
    /// <param name="d">The school appointment whose stage and destination may change.</param>
    /// <param name="n">The pupil, escort or adult at pickup.</param>
    /// <param name="h">The current town time in fractional hours on the 24-hour clock.</param>
    /// <param name="wet">Whether rain requires pupils to go home instead of visiting the playground.</param>
    /// <param name="at">Whether the resident has reached the current target.</param>
    /// <param name="age">Simulation seconds since reaching the current target, or zero before arrival.</param>
    /// <returns><see langword="true"/> while the appointment should remain in the schedule.</returns>
    internal bool Direct(Appointment d, Resident n, double h, bool wet, bool at, double age)
    {
        string title;
        switch (d.Kind)
        {
            case "escort":
            case "pickup":
                var escort = d.Kind == "escort";
                if (escort ? h < 7 || h >= 9.5 : h < 16 - town.Schedule.TravelLead(45) || h >= 17) return false;
                title = escort ? "Walking children to summer classes." : "Meeting children after summer classes.";
                if (at && !d.Meeting.HasValue && h >= (escort ? 7 : 16) &&
                    (escort || town.Schedule.Duties.Values.Any(p => p.Kind == "leaving" && !p.Inside &&
                        town.Resident(p.Actor).Position.Distance(DailySchedule.SchoolGate) < 4) || town.Elapsed - d.Started > 55))
                {
                    if (age > 10) return false;
                    d.Pose = "wave";
                }
                else d.Arrived = -1;
                break;
            case "pupil":
                if (h < 7 || h >= 16) return false;
                title = "Walking to summer classes at Kamila Elementary.";
                if (h < 8) d.Inside = false;
                else if (at && d.Target == DailySchedule.SchoolGate && age > 1.2 + (d.Slot % 6) * .52) d.Inside = true;
                if (d.Inside) title = "Attending Saturday summer classes.";
                else if (at) d.Pose = "wave";
                break;
            case "leaving":
                if (h < 16 || h >= 17.5 || town.Elapsed - d.Started > 300) return false;
                title = "Saying goodbye after summer classes.";
                if (town.Elapsed - d.Started >= .48 * d.Slot) d.Inside = false;
                if (at)
                {
                    d.Pose = "wave";
                    if (age >= 3 + d.Slot * .5)
                    {
                        var home = town.Brain.Residents[n.Id].Home;
                        d.Playground = !wet && town.Brain.AfterSchool(n.Id);
                        d.Target = d.Playground ? new(4.4, 71.1) : new(home.X, home.Z);
                        d.Kind = "home";
                        d.Pose = "";
                        at = false;
                    }
                }
                break;
            case "home":
                if (at || h < 16 || h >= 18 || town.Elapsed - d.Started > 330) return false;
                if (wet && d.Playground)
                {
                    var address = town.Brain.Residents[n.Id].Home;
                    d.Target = new(address.X, address.Z);
                    d.Playground = false;
                }
                title = d.Playground ? "Walking to Iza’s Playground." : "Walking home from school.";
                break;
            default:
                return false;
        }
        return town.Schedule.DirectToMark(d, n, title, at);
    }
}
