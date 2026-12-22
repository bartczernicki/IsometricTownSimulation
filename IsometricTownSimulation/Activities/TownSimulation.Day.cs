using IsometricTownSimulation.Activities;
using IsometricTownSimulation.Events;
using IsometricTownSimulation.Events.Scheduled;
using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Residents;

namespace IsometricTownSimulation;

public sealed partial class TownSimulation
{
    /// <summary>The Saturday bulletin in start-time order, including scenes that run past midnight.</summary>
    public static readonly DailyScene[] Saturday = SaturdayProgram.Scenes;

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

    // Wrap the town clock into [0, 24) even when the hour is negative.
    internal double ClockHour => (hour % 24 + 24) % 24;

    // Rain can come from the selected weather or a temporary simulation event.
    private bool Wet => weather == "rain" || intelligence!.WeatherOverride == "rain";

    private void ResetDay()
    {
        duties.Clear();
        mail.Reset();
        bijou.ClearLine();
        Program.Reset();
        meals.Reset();
        shopHours.Reset();
        dayChanged = true;
        nextProgram = 0;
    }

    internal Resident? NearbyResident(Point point, bool child = false, string? workplace = null, bool meal = false, int preferred = -1, bool preferSameSide = false)
    {
        Resident? best = null;
        var distance = double.MaxValue;
        for (int i = 0; i < population; i++)
        {
            var n = neighbors[i];
            if (n.VehicleId.HasValue || n.Crossing || n.VisitStage is "entering" or "exiting" ||
                duties.ContainsKey(i) || IsDining(i) || !intelligence!.CanAttend(i)) continue;
            if (meal && meals.RecentlyAte(i)) continue;
            var r = intelligence.Residents[i];
            if (r.Role == "newsboy") continue;
            if ((r.Appearance?.Category == "child") != child || workplace != null && r.Workplace.Id != workplace) continue;
            var d = n.Position.Distance(point);
            if (preferSameSide && CrossesRoad(n.Position, point)) d += 36;
            if (n.VisitStage.Length > 0) d += child && ClockHour < 8.5 ? 35 : 2;
            if (i == preferred && (!dayCycle || d < 32)) return n;
            if (d < distance) { distance = d; best = n; }
        }
        return best;
    }

    internal Appointment? Book(Resident? n, string kind, string site, Point target, double yaw = 0, int slot = 0)
    {
        if (n is null) return null;
        var duty = new Appointment(n.Id, kind, site, target, yaw, elapsed) { Slot = slot };
        duties.Add(n.Id, duty);
        n.CachedGoalDestination = null;
        n.GoalNode = -1;
        return duty;
    }

    internal void SkipWalkTo(Appointment d)
    {
        var n = neighbors[d.Actor];
        if (n.VehicleId.HasValue || n.Crossing || !WalkingBodyClear(d.Target, d.Target, cars.Where(c => !c.Pending))) return;
        ResetJourney(n);
        n.VisitStage = "";
        n.Node = NearestWalkNode(d.Target);
        n.Position = d.Target;
        n.Yaw = d.Yaw;
    }

    internal bool StillExpected(Appointment d) => d.Actor < population && duties.GetValueOrDefault(d.Actor) == d &&
        (d.Started >= elapsed - .001 || intelligence!.Assigned(d.Actor));

    internal bool AtMark(Appointment d)
    {
        var n = neighbors[d.Actor];
        return !n.Crossing && n.VisitStage == "" && n.Position.Distance(d.Target) < .04;
    }

    private void UpdateDay(IntelligenceWorld brain)
    {
        var h = ClockHour;
        var wet = Wet;
        // Cross schedule boundaries before releasing the previous appointments.
        // In particular, dismissal must take ownership of the children still in class.
        var halfHour = (int)(h * 2);
        var refresh = dayChanged || elapsed >= nextProgram || lastWet != wet || plannedHalfHour != halfHour;
        // Replacing the seed can restore both the chosen time and a running
        // clock in a single batch. Only an explicit clock setting skips trips.
        var skipped = manualTimeChange && previousClock != h;
        var firstNewResident = previousPopulation ?? population;
        var stageClosing = closingSeek;
        if (refresh)
        {
            plannedHalfHour = halfHour;
            nextProgram = elapsed + .45;
            dayChanged = false;
            lastWet = wet;
            previousClock = h;
            // A resident newly enabled at midnight starts at home or their
            // appointment. Nearby live crossings and car trips keep moving.
            previousPopulation = null;
            manualTimeChange = false;
            closingSeek = false;
            if (skipped) CloseMissedVisits(brain, h, stageClosing);
            WakeHouseholds(brain, h, skipped);
            // Establish who is still at home before a shop, school escort or
            // commute can recruit a resident from their initial pavement node.
            if (openingMorning && skipped) PlanHomes(brain, h, wet, skipped, firstNewResident);
            UpdateCommutes(brain, h, skipped);
            PlanWorkdays(brain, h, skipped, firstNewResident);
            shopHours.Plan(brain, h);
            school.Plan(brain, h, wet, skipped);
            band.Plan(brain, h, wet, skipped);
            victoryGarden.Plan(h, wet);
            meals.Plan(brain, h, wet);
            bijou.Plan(brain, h, skipped);
            PlanVenueVisits(h, skipped, firstNewResident, stageClosing);
            mail.Plan(brain, skipped);
        }

        bijou.AdvanceAdmissions(h);
        ServeCounter(h);
        departing.Clear();
        foreach (var (id, duty) in duties)
        {
            if (id >= population || duty.Started < elapsed - .001 && !brain.Assigned(id) ||
                !Direct(duty, neighbors[id], h, wet))
                departing.Add(id);
            else if (!paused && !duty.Remembered && duty.Arrived >= 0 && elapsed - duty.Arrived >= 7)
                RememberOuting(brain, duty);
        }
        foreach (var id in departing)
        {
            var d = duties[id];
            duties.Remove(id);
            if (d.WalkHome is { } walk)
            {
                if (ReferenceEquals(d.LastIntent, brain.GetCurrentIntent(id)) &&
                    !SleepOffHangover(brain, id, walk, h)) brain.ReleaseDuty(id);
                continue;
            }
            if (StartWalkHome(brain, d)) continue;
            brain.ReleaseDuty(id);
            if (id >= population || brain.CurrentGoal(id) is not null || !brain.CanAttend(id)) continue;
            if (d.Kind is "opening" or "server") brain.RequestActivity(id, "shift-" + id);
            if (d.Kind == "home" && d.Playground) brain.RequestActivity(id, "play");
            else if (d.Kind is "closing" or "home") brain.RequestActivity(id, "bed-" + id);
        }
        if (refresh || departing.Count != 0)
        {
            // Include people whose earlier work or school appointment just
            // ended. A skipped evening does not leave a class on the street.
            PlanHomes(brain, h, wet, skipped, firstNewResident);
            Program.Update(h, wet);
        }
    }

    // Walks take the same physical time at any calendar rate. A held clock
    // starts the walk when the player selects the event.
    internal double TravelLead(double seconds) => dayCycle ? seconds * TownHoursPerSecond : 0;

    private void DayMoments(List<LiveMoment> items)
    {
        foreach (var e in Program.Bulletin)
            if (!e.Resolved) items.Add(new(e.Id, e.Kind, e.Title, e.X, e.Z, Person: e.TargetId));
        foreach (var d in duties.Values)
        {
            if (d.Actor >= population || neighbors[d.Actor].VisitStage == "inside" || paused && !VisibleAtClock(d)) continue;
            if (d.WalkHome != null && d.Pose.Length > 0 && neighbors[d.Actor].VisitStage == "")
            {
                var person = neighbors[d.Actor];
                var headline = d.Pose == "passedout" ? "Passed out outside Ott’s Bar" :
                    d.Pose == "sittingup" ? "Waking up on the sidewalk" : "An unsteady walk home";
                items.Add(new(d.Key, "stagger", headline, person.Position.X, person.Position.Z, Person: d.Actor));
                continue;
            }
            var title = d.Kind switch
            {
                "opening" when d.Pose == "opening" => "Opening " + intelligence!.Site(d.Site).Name,
                "closing" when d.Pose == "closing" => "Closing " + intelligence!.Site(d.Site).Name,
                "escort" when !d.Meeting.HasValue && duties.Values.Any(p => p.Guide == d.Actor &&
                    neighbors[p.Actor].Position.Distance(neighbors[d.Actor].Position) < 4) => "Walking to school together",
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
        var h = ClockHour;
        return d.Kind switch
        {
            "nightpost" => mail.MailHours || dayCycle && h >= 20,
            "usher" or "moviegoer" => h is >= 19 and < 20,
            "garden" => h is >= 9.5 and < 11 && !Wet,
            "band" or "audience" => h is >= 16 and < 17 && !Wet,
            "server" => h >= d.MealHour && h < d.MealHour + 1 && !Wet,
            "recess" => h is >= 10 and < 16 && !Wet,
            "pickup" or "leaving" => h is >= 16 and < 17.5,
            "pupil" => h is >= 7 and < 16,
            "escort" => h is >= 7 and < 9.5,
            "opening" => h >= intelligence!.Site(d.Site).Opens && h < intelligence.Site(d.Site).Opens + .5,
            "closing" => h >= intelligence!.Site(d.Site).Closes && h < intelligence.Site(d.Site).Closes + .5,
            _ => true
        };
    }

    private ActivityPose? AppointmentPose(Resident n)
    {
        // Postal deliveries already use the articulated envelope and handoff in life.js.
        if (!duties.TryGetValue(n.Id, out var d) || d.Kind == "daypost" ||
            (n.Walking && d.Kind != "server") || d.Pose.Length == 0 ||
            n.VisitStage.Length > 0 || paused && !VisibleAtClock(d)) return null;
        return new($"day/{d.Site}/{n.Id}", d.Pose, n.Position.X, n.Position.Z, n.Yaw, d.Progress);
    }

    private bool Direct(Appointment d, Resident n, double h, bool wet)
    {
        if (d.Kind == "evacuation") return incidents.Fire.IsEvacuating(n.Id);
        if (d.Visit != null) return DirectVisit(d, n, h);
        if (d.WalkHome != null) return DirectWalkHome(d, n, d.WalkHome);
        if (d.Kind is "shopkeeper" or "daypost") return DirectWorkday(d, n, h);
        if (d.Kind == "recess") return Recess.Direct(d, n, h, wet);
        if (d.Kind == "band") return band.Direct(d, n, h, wet);
        if (d.Kind is "pupil" or "escort") school.SchoolWalk(d, n, h);
        var gap = n.Position.Distance(d.Target);
        var at = d.Kind is "usher" or "moviegoer" or "nightpost" ? AtMark(d) :
            gap < (d.Kind is "leaving" or "opening" or "closing" or "audience" or "garden" ? .08 : .32) && !n.Crossing && n.VisitStage == "";
        if (at && d.Arrived < 0) d.Arrived = elapsed;
        var age = d.Arrived < 0 ? 0 : elapsed - d.Arrived;
        d.Pose = "";
        d.Progress = 0;
        return d.Kind switch
        {
            "opening" or "closing" => shopHours.Direct(d, n, h, at, age),
            "escort" or "pickup" or "pupil" or "leaving" or "home" => school.Direct(d, n, h, wet, at, age),
            "nightpost" => mail.DirectNight(d, n, h, at),
            "usher" or "moviegoer" => bijou.PictureShowStory(d, h, at) is { } title && DirectToMark(d, n, title, at),
            "garden" => victoryGarden.Direct(d, n, h, wet, at, age),
            "audience" => band.DirectAudience(d, n, h, wet, at),
            "server" => meals.Direct(d, n, h, wet, at, age),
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
            last.DestinationZ == target.Z && last.ActionProgress == d.Progress && last.CommitmentUntil > elapsed) return true;
        var intent = d.LastIntent = new AgentIntent(d.Kind, title, target.X, target.Z, travel, d.Inside,
            false, null, null, site, d.Pose, elapsed + 5, [], d.Progress);
        intelligence!.Assign(n.Id, intent);
        return true;
    }
}
