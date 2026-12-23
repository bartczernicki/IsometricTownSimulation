using IsometricTownSimulation.Events;
using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Housing;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Residents;
using IsometricTownSimulation.Transportation.Roads;
using static IsometricTownSimulation.TownSimulation;

namespace IsometricTownSimulation.Activities;

/// <summary>
/// Assigns each resident a daily appointment and updates it as the clock, weather, or population changes.
/// </summary>
internal sealed class DailySchedule(TownSimulation town)
{
    internal static readonly Point SchoolGate = new(7.5, 60.9), Bandstand = new(7.5, -9.8);

    // Each resident ID maps to one current appointment to prevent double booking.
    private readonly Dictionary<int, Appointment> duties = [];

    // Collect resident IDs here so we can remove finished duties after iterating over them.
    private readonly List<int> departing = [];

    private double nextProgram;
    private int plannedHalfHour = -1;

    // Force a schedule refresh on startup, after a reset, or when town settings change.
    private bool dayChanged = true;

    // Population before the first change since the last refresh, used to identify new residents.
    private int? previousPopulation;

    // Rain at the last refresh, so outdoor plans update as soon as rain starts or stops.
    private bool lastWet;

    // Rain can come from the selected weather or a temporary simulation event.
    internal bool Wet => town.Weather == "rain" || town.Brain.WeatherOverride == "rain";

    internal bool RefreshPending => dayChanged;
    internal bool LastWet => lastWet;
    internal int? PreviousPopulation => previousPopulation;
    internal IReadOnlyDictionary<int, Appointment> Duties => duties;

    internal void RecordPopulationChange(int count) => previousPopulation ??= count;
    internal bool HasDuty(int id) => duties.ContainsKey(id);
    internal bool RemoveDuty(int id) => duties.Remove(id);
    internal void RequestRefresh() => dayChanged = true;

    internal void ResetDay()
    {
        duties.Clear();
        town.Scheduled.Mail.Reset();
        town.Scheduled.Bijou.ClearLine();
        town.Program.Reset();
        town.Scheduled.Meals.Reset();
        town.Scheduled.ShopHours.Reset();
        dayChanged = true;
        nextProgram = 0;
    }

    internal Resident? NearbyResident(Point point, bool child = false, string? workplace = null, bool meal = false, int preferred = -1, bool preferSameSide = false, bool mandatory = false)
    {
        Resident? best = null;
        var distance = double.MaxValue;
        for (int i = 0; i < town.Population; i++)
        {
            var n = town.Residents[i];
            if (n.VehicleId.HasValue || n.Crossing || n.VisitStage is "entering" or "exiting" ||
                duties.ContainsKey(i) || town.Scheduled.IsDining(i) || !town.Brain.CanAttend(i, mandatory: mandatory)) continue;
            if (meal && town.Scheduled.Meals.RecentlyAte(i)) continue;
            var r = town.Brain.Residents[i];
            if (r.Role == "newsboy") continue;
            if ((r.Appearance?.Category == "child") != child || workplace != null && r.Workplace.Id != workplace) continue;
            var d = n.Position.Distance(point);
            if (preferSameSide && town.WalkDetours.CrossesRoad(n.Position, point)) d += 36;
            if (n.VisitStage.Length > 0) d += child && town.ClockHour < 8.5 ? 35 : 2;
            if (i == preferred && (!town.DayCycle || d < 32)) return n;
            if (d < distance) { distance = d; best = n; }
        }
        return best;
    }

    internal Appointment? Book(Resident? n, string kind, string site, Point target,
        DecisionType type, DecisionTrigger trigger, double yaw = 0, int slot = 0)
    {
        if (n is null) return null;
        var duty = new Appointment(n.Id, kind, site, target, yaw, town.Elapsed, type, trigger) { Slot = slot };
        duties.Add(n.Id, duty);
        n.CachedGoalDestination = null;
        n.GoalNode = -1;
        return duty;
    }

    internal void SkipWalkTo(Appointment d)
    {
        var n = town.Residents[d.Actor];
        if (n.VehicleId.HasValue || n.Crossing || !WalkDetours.WalkingBodyClear(d.Target, d.Target, town.Cars.Where(c => !c.Pending))) return;
        Homes.ResetJourney(n);
        n.VisitStage = "";
        n.Node = town.WalkDetours.NearestWalkNode(d.Target);
        n.Position = d.Target;
        n.Yaw = d.Yaw;
    }

    internal bool StillExpected(Appointment d) => d.Actor < town.Population && duties.GetValueOrDefault(d.Actor) == d &&
        (d.Started >= town.Elapsed - .001 || town.Brain.Assigned(d.Actor));

    internal bool AtMark(Appointment d)
    {
        var n = town.Residents[d.Actor];
        return !n.Crossing && n.VisitStage == "" && n.Position.Distance(d.Target) < .04;
    }

    internal void Update(IntelligenceWorld brain)
    {
        var h = town.ClockHour;
        var wet = Wet;
        // Cross schedule boundaries before releasing the previous appointments.
        // In particular, dismissal must take ownership of the children still in class.
        var halfHour = (int)(h * 2);
        var refresh = dayChanged || town.Elapsed >= nextProgram || lastWet != wet || plannedHalfHour != halfHour;
        // Replacing the seed can restore both the chosen time and a running
        // clock in a single batch. Only an explicit clock setting skips trips.
        var skipped = town.Homes.ManualTimeChange && town.Homes.PreviousClock != h;
        var firstNewResident = previousPopulation ?? town.Population;
        var stageClosing = town.VenueVisits.ClosingSeek;
        if (refresh)
        {
            plannedHalfHour = halfHour;
            nextProgram = town.Elapsed + .45;
            dayChanged = false;
            lastWet = wet;
            town.Homes.RecordClock(h);
            // A resident newly enabled at midnight starts at home or their
            // appointment. Nearby live crossings and car trips keep moving.
            previousPopulation = null;
            town.VenueVisits.ClosingSeek = false;
            if (skipped) town.VenueVisits.CloseMissedVisits(brain, h, stageClosing);
            town.Homes.WakeHouseholds(brain, h, skipped);
            // Establish who is still at home before a shop, school escort or
            // commute can recruit a resident from their initial pavement node.
            if (town.Homes.OpeningMorning && skipped) town.Homes.PlanHomes(brain, h, wet, skipped, firstNewResident);
            town.Commutes.Update(brain, h, skipped);
            town.Workdays.Plan(brain, h, skipped, firstNewResident);
            town.Scheduled.ShopHours.Plan(brain, h);
            town.Scheduled.School.Plan(brain, h, wet, skipped);
            town.Scheduled.Band.Plan(brain, h, wet, skipped);
            town.Scheduled.VictoryGarden.Plan(h, wet);
            town.Scheduled.Meals.Plan(brain, h, wet);
            town.Scheduled.Bijou.Plan(brain, h, skipped);
            town.VenueVisits.Plan(h, skipped, firstNewResident, stageClosing);
            town.Scheduled.Mail.Plan(brain, skipped);
        }

        town.Scheduled.Bijou.AdvanceAdmissions(h);
        town.NightWalks.ServeCounter(h);
        departing.Clear();
        foreach (var (id, duty) in duties)
        {
            if (id >= town.Population || duty.Started < town.Elapsed - .001 && !brain.Assigned(id) ||
                !Direct(duty, town.Residents[id], h, wet))
                departing.Add(id);
            else if (!town.Paused && !duty.Remembered && duty.Arrived >= 0 && town.Elapsed - duty.Arrived >= 7)
                town.Stories.RememberOuting(brain, duty);
        }
        foreach (var id in departing)
        {
            var d = duties[id];
            duties.Remove(id);
            if (d.WalkHome != null)
            {
                if (ReferenceEquals(d.LastIntent, brain.GetCurrentIntent(id)) && !town.Homes.SleepOffHangover(brain, d, h))
                    brain.ReleaseDuty(id, d, id < town.Population ? DecisionOutcome.Completed : DecisionOutcome.Interrupted,
                        id < town.Population ? "Arrived home after walking from the bar." : "The walk home was cut short.");
                continue;
            }
            if (town.NightWalks.StartWalkHome(brain, d)) continue;
            d.Release(brain, skipped || id >= town.Population, wet);
            if (id >= town.Population || brain.CurrentGoal(id) is not null || !brain.CanAttend(id)) continue;
            if (d.Kind is "opening" or "server") ResumeShift(brain, id);
            if (d.Kind == "home" && d.Playground)
                brain.RequestActivity(id, "play", false, DecisionType.AssignedActivity,
                    new("After school", "Visit the playground after dismissal.", Eligibility: "Pupil with a free place in dry weather"));
            else if (d.Kind is "closing" or "home")
                brain.RequestActivity(id, "bed-" + id, false, DecisionType.ScheduledObligation,
                    d.Kind == "closing" ? new("Return home", "Go home after closing the shop.",
                        brain.Site(d.Site).Closes, (brain.Site(d.Site).Closes + .5) % 24) :
                        new("Return home", "Go home after school.", 16, 18));
        }
        if (refresh || departing.Count != 0)
        {
            // Include people whose earlier work or school appointment just
            // ended. A skipped evening does not leave a class on the street.
            town.Homes.PlanHomes(brain, h, wet, skipped, firstNewResident);
            town.Program.Update(h, wet);
        }
    }

    internal static void ResumeShift(IntelligenceWorld brain, int id)
    {
        var shift = brain.Site("shift-" + id);
        brain.RequestActivity(id, shift.Id, false, DecisionType.ScheduledObligation,
            new("Return to work", "Resume the assigned shift after a break or a scheduled task.", shift.Opens, shift.Closes));
    }

    // Walks take the same physical time at any calendar rate. A held clock
    // starts the walk when the player selects the event.
    internal double TravelLead(double seconds) => town.DayCycle ? seconds * TownHoursPerSecond : 0;

    internal void DayMoments(List<LiveMoment> items)
    {
        foreach (var e in town.Program.Bulletin)
            if (!e.Resolved) items.Add(new(e.Id, e.Kind, e.Title, e.X, e.Z, Person: e.TargetId));
        foreach (var d in duties.Values)
        {
            if (d.Actor >= town.Population || town.Residents[d.Actor].VisitStage == "inside" || town.Paused && !VisibleAtClock(d)) continue;
            if (d.WalkHome != null && d.Pose.Length > 0 && town.Residents[d.Actor].VisitStage == "")
            {
                var person = town.Residents[d.Actor];
                var headline = d.Pose == "passedout" ? "Passed out outside Ott’s Bar" :
                    d.Pose == "sittingup" ? "Waking up on the sidewalk" : "An unsteady walk home";
                items.Add(new(d.Key, "stagger", headline, person.Position.X, person.Position.Z, Person: d.Actor));
                continue;
            }
            var title = d.Kind switch
            {
                "opening" when d.Pose == "opening" => "Opening " + town.Brain.Site(d.Site).Name,
                "closing" when d.Pose == "closing" => "Closing " + town.Brain.Site(d.Site).Name,
                "escort" when !d.Meeting.HasValue && duties.Values.Any(p => p.Guide == d.Actor &&
                    town.Residents[p.Actor].Position.Distance(town.Residents[d.Actor].Position) < 4) => "Walking to school together",
                "server" when d.Pose == "clearing" => "Clearing a table at Zofia’s",
                _ => ""
            };
            if (title.Length > 0) items.Add(new(d.Key, d.Kind == "server" ? "serving" : d.Kind,
                title, d.Target.X, d.Target.Z, Person: d.Actor));
        }
    }

    // Paused controls can change the hour and weather without advancing a single
    // movement tick. Hide obsolete actions until the residents can replan.
    private bool VisibleAtClock(Appointment d)
    {
        var h = town.ClockHour;
        return d.Kind switch
        {
            "nightpost" => town.Scheduled.Mail.MailHours || town.DayCycle && h >= 20,
            "usher" or "moviegoer" => h is >= 19 and < 20,
            "garden" => h is >= 9.5 and < 11 && !Wet,
            "band" or "audience" => h is >= 16 and < 17 && !Wet,
            "server" => h >= d.MealHour && h < d.MealHour + 1 && !Wet,
            "recess" => h is >= 10 and < 16 && !Wet,
            "pickup" or "leaving" => h is >= 16 and < 17.5,
            "pupil" => h is >= 7 and < 16,
            "escort" => h is >= 7 and < 9.5,
            "opening" => h >= town.Brain.Site(d.Site).Opens && h < town.Brain.Site(d.Site).Opens + .5,
            "closing" => h >= town.Brain.Site(d.Site).Closes && h < town.Brain.Site(d.Site).Closes + .5,
            _ => true
        };
    }

    internal ActivityPose? AppointmentPose(Resident n)
    {
        // Postal deliveries already use the articulated envelope and handoff in life.js.
        if (!duties.TryGetValue(n.Id, out var d) || d.Kind == "daypost" ||
            (n.Walking && d.Kind != "server") || d.Pose.Length == 0 ||
            n.VisitStage.Length > 0 || town.Paused && !VisibleAtClock(d)) return null;
        return new($"day/{d.Site}/{n.Id}", d.Pose, n.Position.X, n.Position.Z, n.Yaw, d.Progress);
    }

    private bool Direct(Appointment d, Resident n, double h, bool wet)
    {
        if (d.Kind == "evacuation") return town.Events.Incidents.Fire.IsEvacuating(n.Id);
        if (d.Visit != null) return town.VenueVisits.DirectVisit(d, n, h);
        if (d.WalkHome != null) return town.NightWalks.DirectWalkHome(d, n, d.WalkHome);
        if (d.Kind is "shopkeeper" or "daypost") return town.Workdays.DirectWorkday(d, n, h);
        if (d.Kind == "recess") return town.Scheduled.Recess.Direct(d, n, h, wet);
        if (d.Kind == "band") return town.Scheduled.Band.Direct(d, n, h, wet);
        if (d.Kind is "pupil" or "escort") town.Scheduled.School.SchoolWalk(d, n, h);
        var gap = n.Position.Distance(d.Target);
        var at = d.Kind is "usher" or "moviegoer" or "nightpost" ? AtMark(d) :
            gap < (d.Kind is "leaving" or "opening" or "closing" or "audience" or "garden" ? .08 : .32) && !n.Crossing && n.VisitStage == "";
        if (at && d.Arrived < 0) d.Arrived = town.Elapsed;
        var age = d.Arrived < 0 ? 0 : town.Elapsed - d.Arrived;
        d.Pose = "";
        d.Progress = 0;
        return d.Kind switch
        {
            "opening" or "closing" => town.Scheduled.ShopHours.Direct(d, n, h, at, age),
            "escort" or "pickup" or "pupil" or "leaving" or "home" => town.Scheduled.School.Direct(d, n, h, wet, at, age),
            "nightpost" => town.Scheduled.Mail.DirectNight(d, n, h, at),
            "usher" or "moviegoer" => town.Scheduled.Bijou.PictureShowStory(d, h, at) is { } title && DirectToMark(d, n, title, at),
            "garden" => town.Scheduled.VictoryGarden.Direct(d, n, h, wet, at, age),
            "audience" => town.Scheduled.Band.DirectAudience(d, n, h, wet, at),
            "server" => town.Scheduled.Meals.Direct(d, n, h, wet, at, age),
            _ => DirectToMark(d, n, "", at)
        };
    }

    internal bool DirectToMark(Appointment d, Resident n, string title, bool at, string? site = null)
    {
        site ??= d.Site;
        var target = d.Inside && d.Kind is "leaving" or "recess" ? SchoolGate : d.Target;
        var travel = !at && !d.Inside;
        var last = d.LastIntent;
        if (last is not null && last.Activity == d.Kind && last.Narrative == title && last.Gesture == d.Pose &&
            last.AffordanceId == site && last.Travelling == travel && last.Inside == d.Inside && last.DestinationX == target.X &&
            last.DestinationZ == target.Z && last.ActionProgress == d.Progress && last.CommitmentUntil > town.Elapsed) return true;
        var intent = d.LastIntent = new AgentIntent(d.Kind, title, target.X, target.Z, travel, d.Inside,
            false, null, null, site, d.Pose, town.Elapsed + 5, [], d.Progress);
        d.Assign(town.Brain, intent);
        return true;
    }
}
