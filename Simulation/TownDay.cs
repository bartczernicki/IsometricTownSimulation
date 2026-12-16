using Americana.Simulation.Intelligence;

namespace Americana.Simulation;

public sealed partial class TownSimulation
{
    public sealed record DailyScene(string Kind, string Title, double Start, double End, string Where)
    {
        public bool Includes(double h) => Start <= End ? h >= Start && h < End : h >= Start || h < End;
    }
    public static readonly DailyScene[] Saturday =
    [
        new("strays", "Midnight in the wash yard", 0, 4, "Elm Court laundry"),
        new(BarClosing, "Ott’s Bar lets out", BarCloseHour, 2.5, "Ott’s Bar"),
        new("edition", "The first edition", 4.5, 6.5, "Maplewood Daily News"),
        new("produce", "Fresh produce for Parker’s", 5, 6, "Parker’s Fresh Market"),
        new("provisions", "Breakfast supplies for Zofia’s", 5, 6, "Zofia’s Diner"),
        new("schoolrun", "Walking to summer classes", 7, 8.5, "Kamila Elementary"),
        new("garden", "The victory garden", 9.5, 11, "Maple Court garden"),
        new("recess", "Recess at Iza’s Playground", 10, 11, "Kamila Elementary"),
        new("lunch", "The lunch rush", 12, 13, "Zofia’s Diner"),
        new("studio", "Swing dance class", 14, 15, "Maplewood Dance Studio"),
        new("dismissal", "School lets out", 16, 16.5, "Kamila Elementary"),
        new("concert", "Maplewood Municipal Band", 16, 17, "The Saturday Bandstand"),
        new("liquor", "Liquor delivery at Ott’s Bar", 16, 17, "Ott’s Bar"),
        new("dinner", "The dinner rush", 18, 19, "Zofia’s Diner"),
        new("bijou", "Tickets for the evening show", 19, 20, "The Bijou Theatre"),
        new("nightowl", "Swing at Ott’s Bar", 21, 2, "Ott’s Bar")
    ];

    private static readonly Point CabbageRow = new(-33.46, 80.45), TomatoRow = new(-33.04, 82.7);
    private static readonly Point SchoolGate = new(7.5, 60.9), Bandstand = new(7.5, -9.8);
    private static readonly string[] ShopDoors =
        ["bakery", "diner", "gas", "hardware", "barber", "pharmacy", "books", "theater", "market", "cooperative"];

    private sealed class Appointment(int actor, string kind, string site, Point target, double yaw, double start)
    {
        public readonly int Actor = actor;
        public string Kind = kind;
        public readonly string Site = site;
        public Point Target = target;
        public double Yaw = yaw;
        public double Started = start;
        public Point? Meeting;
        public bool Playground;
        public bool HasTray;
        public int MealHour;
        public bool Returning;
        public double LeaveHome;
        public bool Remembered;
        public Visit? Visit;
        public NightWalk? WalkHome;
        public AgentIntent? LastIntent;
        public double Arrived = -1;
        public int Guide = -1;
        public int Slot;
        public bool Inside;
        public string Pose = "";
        public double Progress;
        public string Key => $"{Kind}/{Site}/{Actor}/{Started:R}";
    }

    // Each resident ID maps to one current appointment to prevent double booking.
    private readonly Dictionary<int, Appointment> duties = [];

    // HashSet.Add returns true only for a new window key, so lunch starts once even if
    // the clock stays at noon. Removing the key when the window ends allows the next lunch.
    private readonly HashSet<string> windows = [];

    // Keep each scene's incident by kind so updates preserve its ID and start time.
    private readonly Dictionary<string, SocietyIncident> performances = [];

    // For each diner, true means the meal interrupted a shift they can resume afterward.
    private readonly Dictionary<int, bool> diners = [];

    // Each resident's last meal end time in elapsed seconds. The 90-second wait between
    // visits resets when a new meal service starts.
    private readonly Dictionary<int, double> lastMeal = [];

    // Remember each shop's last key holder so the same employee can close up if available.
    private readonly Dictionary<string, int> keepers = [];

    // Collect resident IDs here so we can remove finished duties after iterating over them.
    private readonly List<int> departing = [];

    // Deadlines in elapsed simulation seconds for the next schedule check and diner invitations.
    private double nextProgram, nextMeal;

    // The event counter gives each occurrence a unique ID. The last planned half-hour
    // tells us when to refresh the schedule at the next boundary.
    private int occurrence, plannedHalfHour = -1;

    // Force a schedule refresh on startup, after a reset, or when town settings change.
    private bool dayChanged = true;

    // Population before the first change since the last refresh, used to identify new residents.
    private int? previousPopulation;

    // Rain at the last refresh, so outdoor plans update as soon as rain starts or stops.
    private bool lastWet;

    // Wrap the town clock into [0, 24) even when the hour is negative.
    private double ClockHour => (hour % 24 + 24) % 24;

    // Rain can come from the selected weather or a temporary simulation event.
    private bool Wet => weather == "rain" || intelligence!.WeatherOverride == "rain";

    private void ResetDay()
    {
        duties.Clear();
        nightClerk = -1;
        ClearLine();
        windows.Clear();
        performances.Clear();
        diners.Clear();
        lastMeal.Clear();
        keepers.Clear();
        dayChanged = true;
        nextProgram = nextMeal = 0;
    }

    private bool Enter(string key, bool active)
    {
        if (active) return windows.Add(key);
        windows.Remove(key);
        return false;
    }

    private Neighbor? NearbyResident(Point point, bool child = false, string? workplace = null, bool meal = false, int preferred = -1, bool preferSameSide = false)
    {
        Neighbor? best = null;
        var distance = double.MaxValue;
        for (int i = 0; i < population; i++)
        {
            var n = neighbors[i];
            if (n.VehicleId.HasValue || n.Crossing || n.VisitStage is "entering" or "exiting" ||
                duties.ContainsKey(i) || diners.ContainsKey(i) || !intelligence!.CanAttend(i)) continue;
            if (meal && lastMeal.TryGetValue(i, out var last) && elapsed - last < 90) continue;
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

    private Appointment? Book(Neighbor? n, string kind, string site, Point target, double yaw = 0, int slot = 0)
    {
        if (n is null) return null;
        var duty = new Appointment(n.Id, kind, site, target, yaw, elapsed) { Slot = slot };
        duties.Add(n.Id, duty);
        n.CachedGoalDestination = null;
        n.GoalNode = -1;
        return duty;
    }

    private void SkipWalkTo(Appointment d)
    {
        var n = neighbors[d.Actor];
        if (n.VehicleId.HasValue || n.Crossing || !WalkingBodyClear(d.Target, d.Target, cars.Where(c => !c.Pending))) return;
        ResetJourney(n);
        n.VisitStage = "";
        n.Node = NearestWalkNode(d.Target);
        n.Position = d.Target;
        n.Yaw = d.Yaw;
    }

    private bool StillExpected(Appointment d) => d.Actor < population && duties.GetValueOrDefault(d.Actor) == d &&
        (d.Started >= elapsed - .001 || intelligence!.Assigned(d.Actor));

    private bool AtMark(Appointment d)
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
            PlanDay(brain, h, wet, skipped);
            PlanPictureShow(brain, h, skipped);
            PlanNightlife(brain, h, skipped, firstNewResident, stageClosing);
            PlanMailShift(brain, skipped);
        }

        AdvanceAdmissions(h);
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
            UpdateProgram(h, wet);
        }
    }

    // Walks take the same physical time at any calendar rate. A held clock
    // starts the walk when the player selects the event.
    private double TravelLead(double seconds) => dayCycle ? seconds * TownHoursPerSecond : 0;

    private void PlanDay(IntelligenceWorld brain, double h, bool wet, bool skipped)
    {
        var lead = TravelLead(45);
        foreach (var id in ShopDoors)
        {
            var store = brain.Site(id);
            void Shift(string kind, double at)
            {
                if (!Enter(kind + "/" + id, h >= at - lead && h < at + .5)) return;
                var entry = new Point(store.X, store.Z);
                var door = walks.Where(w => w.Entrance).MinBy(w => w.Position.Distance(entry))!;
                // Give the keys to a member of the actual staff. Prefer the
                // same keeper at closing if they can get back to the door.
                var keeper = NearbyResident(entry, workplace: store.PlaceId, preferred: keepers.GetValueOrDefault(id, -1));
                if (keeper is null) return;
                keepers[id] = keeper.Id;
                var outwards = door.Outward;
                var target = door.Position + outwards * .92 + new Point(outwards.Z, -outwards.X) * .64;
                Book(keeper, kind, id, target, Math.Atan2(-outwards.X, -outwards.Z));
            }
            if (!TownStaff.HasOwner(id, population)) Shift("opening", store.Opens);
            Shift("closing", store.Closes);
        }

        var startClass = Enter("classes", h >= 7 && h < 16);
        var schoolWalk = Enter("schoolrun", h >= 7 && h < 8.5);
        // Scrubbing back from the afternoon stays within class hours.
        // Start a fresh walk with escorts even if today's pupils were already inside.
        if (schoolWalk && !startClass)
        {
            foreach (var pupil in duties.Values.Where(d => d.Kind is "pupil" or "escort" or "recess").ToArray())
            {
                brain.ReleaseDuty(pupil.Actor);
                duties.Remove(pupil.Actor);
            }
        }
        if (h is >= 7 and < 16)
        {
            // A late riser, a pupil in a crossing or one just added by the
            // population slider gets the next free desk, never a second one.
            Span<bool> filled = stackalloc bool[24];
            filled.Clear();
            foreach (var pupil in duties.Values)
            {
                if (pupil.Kind == "leaving") ReturnToClass(pupil);
                if (pupil.Kind is "pupil" or "recess") filled[pupil.Slot] = true;
            }
            for (int i = 0; i < filled.Length; i++)
            {
                if (filled[i]) continue;
                var leader = i is 1 or 3 ? duties.Values.FirstOrDefault(g => g.Kind == "escort" && g.Slot == i - 1) : null;
                var child = NearbyResident(leader?.Meeting ?? SchoolGate, true);
                if (child is null) break;
                var d = Book(child, "pupil", "school", SchoolGate, Math.PI, i)!;
                if (i is 0 or 2 && h < 8.5 && !duties.Values.Any(g => g.Kind == "escort" && g.Slot == i))
                {
                    var adult = NearbyResident(child.Position);
                    if (adult != null)
                    {
                        var guide = Book(adult, "escort", "school", SchoolGate + new Point(i == 0 ? -1.6 : 1.6, .45), Math.PI, i)!;
                        // Assemble at a shared pavement node before starting the school walk.
                        guide.Meeting = walks.Take(StreetCornerCount).MinBy(w =>
                            w.Position.Distance(child.Position) + w.Position.Distance(adult.Position) +
                            .35 * w.Position.Distance(SchoolGate))!.Position;
                        d.Guide = guide.Actor;
                    }
                }
                if (leader is not null) d.Guide = leader.Actor;
            }
        }
        PlanRecess(brain, h, wet, skipped);
        if (Enter("pickup", h >= 16 - lead && h < 16.5))
        {
            for (int i = 0; i < 2; i++)
                Book(NearbyResident(SchoolGate), "pickup", "school", SchoolGate + new Point(i == 0 ? -2.5 : 2.5, .76), i == 0 ? Math.PI / 2 : -Math.PI / 2, i);
        }
        if (Enter("dismissal", h >= 16 && h < 16.5))
        {
            var count = 0;
            foreach (var pupil in duties.Values.Where(d => d.Kind is "pupil" or "recess"))
            {
                if (pupil.Kind == "recess") brain.EndRecess(pupil.Actor);
                pupil.Kind = "leaving";
                pupil.Arrived = -1;
                pupil.Slot = count++;
                pupil.Started = elapsed;
                pupil.Guide = -1;
                pupil.Target = GatePosition(pupil.Slot);
                pupil.Inside = neighbors[pupil.Actor].VisitStage == "inside";
            }
            // A direct clock jump has no earlier attendance to replay. Use real
            // pupils at the gate or nearby for the walk home.
            for (; count < 5; count++)
                Book(NearbyResident(SchoolGate, true), "leaving", "school", GatePosition(count), 0, count);
        }

        PlanBand(brain, h, wet, skipped);
        if (Enter("audience", !wet && h >= 16 - lead && h < 17 && performances.GetValueOrDefault("concert")?.Resolved != true))
        {
            for (var i = 0; i < 6; i++)
                Book(NearbyResident(Bandstand), "audience", "gazebo",
                    Bandstand + new Point(-2.55 + i * 1.01, 2.67 + (i % 2) * .44), Math.PI + (i - 2.5) * .24, i);
            for (var i = 0; i < 2; i++)
            {
                var spectator = NearbyResident(new(7, -6));
                if (spectator is not null && !brain.RequestActivity(spectator.Id, "bench-2", true)) break;
            }
        }
        if (Enter("garden", !wet && h >= 9.5 - TravelLead(32) && h < 11 &&
            performances.GetValueOrDefault("garden")?.Resolved != true))
        {
            Book(NearbyResident(CabbageRow), "garden", "allotment", CabbageRow, -Math.PI / 2);
            Book(NearbyResident(TomatoRow), "garden", "allotment", TomatoRow, Math.PI / 2, 1);
        }
        ManageMeals(brain, h, wet);
    }

    private bool MealWindow(double h, int start) => h >= start - TravelLead(22) && h < start + 1;

    private void ManageMeals(IntelligenceWorld brain, double h, bool wet)
    {
        var lunch = MealWindow(h, 12);
        var dinner = MealWindow(h, 18);
        foreach (var (id, working) in diners.ToArray())
        {
            if (id < population && brain.CurrentGoal(id) is "diner" or "cafe") continue;
            diners.Remove(id);
            lastMeal[id] = elapsed;
            if (working && id < population && brain.CurrentGoal(id) is null)
                brain.RequestActivity(id, "shift-" + id);
        }
        var lunchStarted = Enter("lunch", lunch);
        var dinnerStarted = Enter("dinner", dinner);
        if (lunchStarted || dinnerStarted)
        {
            nextMeal = elapsed;
            lastMeal.Clear();
            var door = new Point(-.5, 34.9);
            var server = NearbyResident(door, workplace: brain.Site("diner").PlaceId) ?? NearbyResident(door);
            if (server != null) Book(server, "server", "diner", new(-.5, 35.9))!.MealHour = dinner ? 18 : 12;
        }
        if (!lunch && !dinner || elapsed < nextMeal || diners.Count >= 10) return;
        nextMeal = elapsed + 2.5;
        for (var i = 0; i < 3 && diners.Count < 10; i++)
        {
            var guest = NearbyResident(new(-6, 36), meal: true);
            if (guest is null) break;
            var id = guest.Id;
            var working = brain.CurrentGoal(id) == "shift-" + id;
            if (!wet && brain.Meal(id, "cafe", dinner) || brain.Meal(id, "diner", dinner)) diners.Add(id, working);
            else break;
        }
    }

    private int? ApproachingMeal(bool wet)
    {
        // A visit during the walk to a meal should show a real customer. Once
        // service starts, frame the tables, or the diner entrance in the rain.
        if (!wet && intelligence!.Site("cafe").Occupancy > 0) return null;
        var door = new Point(-.5, 34.9);
        var patio = new Point(-9, 35.65);
        int? guest = null;
        var best = double.MaxValue;
        foreach (var id in diners.Keys)
        {
            if (id >= population) continue;
            var n = neighbors[id];
            if (wet && n.Position.Distance(door) < 1.6 && n.VisitStage.Length > 0) return null;
            if (n.VehicleId.HasValue || n.VisitStage == "inside") continue;
            var distance = n.Position.Distance(wet ? door : patio);
            if (distance < best) { guest = id; best = distance; }
        }
        return guest;
    }

    private void UpdateProgram(double h, bool wet, bool refreshOnly = false)
    {
        foreach (var show in Saturday)
        {
            // Deliveries follow their actual trucks and finish when the last crate is received.
            if (show.Kind is "produce" or "provisions" or "liquor") continue;
            performances.TryGetValue(show.Kind, out var prior);
            var closingCrowd = show.Kind == BarClosing && ClosingCrowdAtDoor;
            var during = show.Includes(h) || show.Kind == "recess" && duties.Values.Any(d => d.Kind == "recess") ||
                show.Kind == BarClosing && (closingCrowd || prior != null && !venues[0].IsOpen(h));
            if (!during)
            {
                if (prior != null) performances.Remove(show.Kind);
                continue;
            }
            // The press and the club can be staffed again when the population
            // is restored. Keep the original ID and bubble timer in that case.
            if (prior?.Resolved == true && show.Kind is not ("nightowl" or "edition") ||
                refreshOnly && prior == null) continue;
            var cancelled = show.Kind is "concert" or "garden" or "recess" && wet;
            var actor = show.Kind switch
            {
                "schoolrun" => duties.Values.FirstOrDefault(d => d.Actor < population && d.Kind == "pupil" && !d.Inside &&
                    neighbors[d.Actor].VisitStage != "inside" && (h >= 8 || neighbors[d.Actor].Position.Distance(d.Target) > .4)),
                "recess" => duties.Values.FirstOrDefault(d => d.Kind == "recess" && d.Actor < population && d.Pose.Length > 0)
                    ?? duties.Values.FirstOrDefault(d => d.Kind == "recess" && d.Actor < population && neighbors[d.Actor].VisitStage != "inside"),
                "dismissal" => duties.Values.FirstOrDefault(d => d.Actor < population && d.Kind == "leaving" && !d.Inside &&
                    neighbors[d.Actor].VisitStage != "inside" && neighbors[d.Actor].Position.Distance(SchoolGate) < 7),
                "bijou" when usher?.Pose is "usher" or "doorman" && ticketLine.Count > 0 &&
                    (prior != null || ticketLine[0].Pose == "ticket") => usher,
                "studio" => duties.Values.FirstOrDefault(d => d.Site == "studio" && d.Pose == "swingdance"),
                "nightowl" => duties.Values.FirstOrDefault(d => d.Actor < population && d.Pose == "piano"),
                "edition" => duties.Values.FirstOrDefault(d => d.Actor < population && d.Pose == "printing"),
                "garden" => duties.Values.FirstOrDefault(d => d.Actor < population && d.Kind == "garden" && d.Pose.Length > 0),
                "concert" => duties.Values.FirstOrDefault(d => d.Actor < population && d.Kind == "band" && d.Pose.Length > 0),
                _ => null
            };
            var person = show.Kind switch
            {
                "schoolrun" or "dismissal" or "recess" => actor?.Actor,
                "lunch" or "dinner" => ApproachingMeal(wet),
                _ => null
            };
            var target = show.Kind switch
            {
                _ when person.HasValue => neighbors[person.Value].Position,
                "concert" => Bandstand,
                "bijou" => (TicketStand + TicketPosition(0)) * .5,
                BarClosing => venues[0].Doorstep,
                "strays" => WashYard,
                "garden" => (TomatoRow + CabbageRow) * .5,
                "nightowl" or "edition" or "studio" when actor?.Visit is { } v => v.Building.Center,
                "lunch" or "dinner" => wet ? new Point(-.5, 35.5) : new Point(-8, 36),
                _ => SchoolGate
            };
            var available = show.Kind is "lunch" or "dinner"
                ? diners.Keys.Any(id => id < population) || duties.Values.Any(d => d.Actor < population && d.Kind == "server")
                : show.Kind == "strays" || closingCrowd || actor is not null;
            if (prior is null && !available && !cancelled) continue;
            var live = prior ?? new SocietyIncident($"event-day-{++occurrence}", show.Kind, null, false, "",
                elapsed, double.MaxValue, show.Title);
            var finished = cancelled || !available;
            performances[show.Kind] = live with { X = target.X, Z = target.Z,
                TargetId = person,
                Resolved = finished, Resolution = cancelled ? "Cancelled because of rain." :
                    !finished ? "" : show.Kind == BarClosing ? "The guests cleared the bar." : "Finished" };
        }
    }

    private void DayMoments(List<LiveMoment> items)
    {
        foreach (var e in performances.Values)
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
            "nightpost" => MailHours || dayCycle && h >= 20,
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

    private ActivityPose? AppointmentPose(Neighbor n)
    {
        // Postal deliveries already use the articulated envelope and handoff in life.js.
        if (!duties.TryGetValue(n.Id, out var d) || d.Kind == "daypost" ||
            (n.Walking && d.Kind != "server") || d.Pose.Length == 0 ||
            n.VisitStage.Length > 0 || paused && !VisibleAtClock(d)) return null;
        return new($"day/{d.Site}/{n.Id}", d.Pose, n.Position.X, n.Position.Z, n.Yaw, d.Progress);
    }

    // Spread even a full class along the frontage, two rows deep. A queue
    // extending out from the door would place the back rows in the road.
    private static Point GatePosition(int slot) =>
        SchoolGate + new Point((slot % 12 - 5.5) * .86, .13 + (slot / 12) * .6);

    private void SchoolWalk(Appointment d, Neighbor n, double h)
    {
        var adult = d.Kind == "escort" ? d : duties.GetValueOrDefault(d.Guide);
        if (adult?.Meeting is Point meet && (elapsed - adult.Started >= 22 ||
            neighbors[adult.Actor].Position.Distance(meet) < 1.1 &&
            duties.Values.All(child => child.Guide != adult.Actor || neighbors[child.Actor].Position.Distance(meet) < 1.5)))
            adult.Meeting = null;
        var next = adult?.Meeting ?? (d.Kind == "escort"
            ? SchoolGate + new Point(d.Slot == 0 ? -2.25 : 2.25, .7)
            : h < 8 ? GatePosition(d.Slot) : SchoolGate);
        if (next != d.Target)
        {
            d.Target = next;
            d.Arrived = -1;
        }
    }

    private double GroupStep(Neighbor n, double dt)
    {
        if (!duties.TryGetValue(n.Id, out var d) || d.Kind is not ("pupil" or "escort")) return dt;
        var adult = d.Kind == "escort" ? d : duties.GetValueOrDefault(d.Guide);
        if (adult == null || adult.Meeting.HasValue) return dt;
        // The leading walker slows for the rest of the party. Nobody waits in a crossing.
        var own = n.Position.Distance(SchoolGate);
        foreach (var other in duties.Values)
        {
            if (other.Actor == n.Id || other.Actor != adult.Actor && other.Guide != adult.Actor) continue;
            var companion = neighbors[other.Actor];
            if (companion.Position.Distance(SchoolGate) - own > 1.5 && n.Position.Distance(companion.Position) < 8)
                return dt * .48;
        }
        return dt;
    }

    private bool Direct(Appointment d, Neighbor n, double h, bool wet)
    {
        if (d.Kind == "evacuation") return fire?.Evacuees.ContainsKey(n.Id) == true;
        if (d.Visit != null) return DirectVisit(d, n, h);
        if (d.WalkHome != null) return DirectWalkHome(d, n, d.WalkHome);
        if (d.Kind is "shopkeeper" or "daypost") return DirectWorkday(d, n, h);
        if (d.Kind == "recess") return DirectRecess(d, n, h, wet);
        if (d.Kind == "band") return DirectMusician(d, n, h, wet);
        if (d.Kind is "pupil" or "escort") SchoolWalk(d, n, h);
        var gap = n.Position.Distance(d.Target);
        var at = d.Kind is "usher" or "moviegoer" or "nightpost" ? AtMark(d) :
            gap < (d.Kind is "leaving" or "opening" or "closing" or "audience" or "garden" ? .08 : .32) && !n.Crossing && n.VisitStage == "";
        if (at && d.Arrived < 0) d.Arrived = elapsed;
        var age = d.Arrived < 0 ? 0 : elapsed - d.Arrived;
        d.Pose = "";
        d.Progress = 0;
        var title = "";
        switch (d.Kind)
        {
            case "opening":
            case "closing":
                var shop = intelligence!.Site(d.Site);
                var opening = d.Kind == "opening";
                var edge = opening ? shop.Opens : shop.Closes;
                if (h < edge - TravelLead(45) || h >= edge + .5 || elapsed - d.Started > 145) return false;
                title = (opening ? "Opening " : "Closing ") + shop.Name + ".";
                if (h < edge) d.Arrived = -1;
                else if (at)
                {
                    if (age >= 7) return false;
                    d.Pose = d.Kind;
                    d.Progress = age / 7;
                }
                break;
            case "escort":
            case "pickup":
                var escort = d.Kind == "escort";
                if (escort ? h < 7 || h >= 9.5 : h < 16 - TravelLead(45) || h >= 17) return false;
                title = escort ? "Walking children to summer classes." : "Meeting children after summer classes.";
                if (at && !d.Meeting.HasValue && h >= (escort ? 7 : 16) &&
                    (escort || duties.Values.Any(p => p.Kind == "leaving" && !p.Inside && neighbors[p.Actor].Position.Distance(SchoolGate) < 4) || elapsed - d.Started > 55))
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
                else if (at && d.Target == SchoolGate && age > 1.2 + (d.Slot % 6) * .52) d.Inside = true;
                if (d.Inside) title = "Attending Saturday summer classes.";
                else if (at) d.Pose = "wave";
                break;
            case "leaving":
                if (h < 16 || h >= 17.5 || elapsed - d.Started > 300) return false;
                title = "Saying goodbye after summer classes.";
                if (elapsed - d.Started >= .48 * d.Slot) d.Inside = false;
                if (at)
                {
                    d.Pose = "wave";
                    if (age >= 3 + d.Slot * .5)
                    {
                        var home = intelligence!.Residents[n.Id].Home;
                        d.Playground = !wet && d.Slot % 2 == 0;
                        d.Target = d.Playground ? new(4.4, 71.1) : new(home.X, home.Z);
                        d.Kind = "home";
                        d.Pose = "";
                        at = false;
                    }
                }
                break;
            case "home":
                if (at || h < 16 || h >= 18 || elapsed - d.Started > 330) return false;
                if (wet && d.Playground)
                {
                    var address = intelligence!.Residents[n.Id].Home;
                    d.Target = new(address.X, address.Z);
                    d.Playground = false;
                }
                title = d.Playground ? "Walking to Iza’s Playground." : "Walking home from school.";
                break;
            case "nightpost":
                if (!MailHours && !(dayCycle && h >= 20)) return false;
                title = MailStory(d, at);
                break;
            case "usher":
            case "moviegoer":
                if (PictureShowStory(d, h, at) is not { } atTheatre) return false;
                title = atTheatre;
                break;
            case "garden":
                if (wet || h < 9.5 - TravelLead(32) || h >= 11) return false;
                title = !at ? "Walking to the victory plots at Maple Court." :
                    d.Slot == 0 ? "Watering cabbages in the victory garden." : "Picking ripe tomatoes for the diner.";
                if (at && h >= 9.5)
                {
                    d.Pose = d.Slot == 0 ? "watering" : "harvest";
                    d.Progress = age % 8 / 8;
                }
                break;
            case "audience":
                if (wet || h < 16 - TravelLead(45) || h >= 17) return false;
                title = "Enjoying the concert in the square.";
                if (at && h >= 16)
                {
                    d.Pose = "applause";
                    d.Progress = elapsed % 4 / 4;
                }
                break;
            case "server":
                if (!MealWindow(h, d.MealHour)) return false;
                title = d.MealHour == 18
                    ? wet ? "Serving dinner indoors." : "Serving the dinner crowd at Zofia’s."
                    : wet ? "Serving the lunch crowd indoors." : "Serving the blue-plate special at Zofia’s.";
                if (wet)
                {
                    d.Target = new(-.5, 34.9);
                    d.HasTray = false;
                    d.Arrived = -1;
                    d.Slot = 0;
                    d.Inside = n.VisitStage is "inside" or "entering" || n.Position.Distance(d.Target) < .32;
                }
                else
                {
                    d.Inside = false;
                    if (at && age > 4)
                    {
                        d.HasTray = true;
                        d.Target = d.Slot % 2 == 0 ? new(-6 - 3 * (d.Slot / 2 % 3), 36.9) : new(-.5, 35.9);
                        d.Slot++;
                        d.Arrived = -1;
                        at = false;
                    }
                    if (d.HasTray) d.Pose = d.Slot % 2 == 1 && at ? "clearing" : "serving";
                    d.Yaw = at ? Math.PI : n.Yaw;
                }
                break;
        }
        return DirectToMark(d, n, title, at);
    }

    private bool DirectToMark(Appointment d, Neighbor n, string title, bool at, string? site = null)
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
