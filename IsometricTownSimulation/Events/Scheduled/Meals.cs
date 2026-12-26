using IsometricTownSimulation.Activities;
using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Residents;

namespace IsometricTownSimulation.Events.Scheduled;

/// <summary>
/// Runs lunch and dinner at Zofia’s. Invites nearby diners, directs the server
/// between the kitchen and patio, and sends workers back to interrupted shifts.
/// Rain moves service indoors.
/// </summary>
internal sealed class Meals(TownSimulation town)
{
    // For each diner, true means the meal interrupted a shift they can resume afterward.
    private readonly Dictionary<int, bool> diners = [];

    // Each resident's last meal end time in elapsed seconds. The 90-second wait between
    // visits resets when a new meal service starts.
    private readonly Dictionary<int, double> lastMeal = [];
    private double nextMeal;

    internal bool IsDining(int id) => diners.ContainsKey(id);
    internal bool RecentlyAte(int id) => lastMeal.TryGetValue(id, out var last) && town.Elapsed - last < 90;
    internal bool HasGuests => diners.Keys.Any(id => id < town.Population) ||
        town.Schedule.Duties.Values.Any(d => d.Actor < town.Population && d.Kind == "server");

    internal void Reset()
    {
        diners.Clear();
        lastMeal.Clear();
        nextMeal = 0;
    }

    /// <summary>
    /// Includes travel time before lunch or dinner and one town hour of service.
    /// </summary>
    /// <param name="h">The current town time in fractional hours on the 24-hour clock.</param>
    /// <param name="start">The scheduled hour of service, 12 for lunch or 18 for dinner.</param>
    /// <returns><see langword="true"/> while guests can approach or attend the meal.</returns>
    internal bool MealWindow(double h, int start) => h >= start - town.Schedule.TravelLead(22) && h < start + 1;

    /// <summary>
    /// Books a server at the start of each service, admits up to ten diners at a time
    /// and resumes interrupted shifts for eligible guests who have finished eating.
    /// </summary>
    /// <param name="brain">The controller used to assign meals and restore work goals.</param>
    /// <param name="h">The current town time in fractional hours on the 24-hour clock.</param>
    /// <param name="wet">Whether rain restricts new meals to indoor service.</param>
    internal void Plan(IntelligenceWorld brain, double h, bool wet)
    {
        var lunch = MealWindow(h, 12);
        var dinner = MealWindow(h, 18);
        foreach (var (id, working) in diners.ToArray())
        {
            if (id < town.Population && brain.CurrentGoal(id) is "diner" or "cafe") continue;
            diners.Remove(id);
            lastMeal[id] = town.Elapsed;
            if (working && id < town.Population && brain.CurrentGoal(id) is null)
                DailySchedule.ResumeShift(brain, id);
        }
        var lunchStarted = town.Program.Enter("lunch", lunch);
        var dinnerStarted = town.Program.Enter("dinner", dinner);
        if (lunchStarted || dinnerStarted)
        {
            nextMeal = town.Elapsed;
            lastMeal.Clear();
            var door = new Point(-.5, 34.9);
            var server = town.Schedule.NearbyResident(door, workplace: brain.Site("diner").PlaceId, mandatory: true)
                ?? town.Schedule.NearbyResident(door);
            var hour = dinner ? 18 : 12;
            if (server != null)
                town.Schedule.Book(server, "server", "diner", new(-.5, 35.9), DecisionType.AssignedActivity,
                    new("Meal service", "Serve the diners at Zofia’s.", hour, hour + 1,
                        Eligibility: "Available adult, preferably diner staff"))!.MealHour = hour;
        }
        if (!lunch && !dinner || town.Elapsed < nextMeal || diners.Count >= 10) return;
        nextMeal = town.Elapsed + 2.5;
        if (!wet)
        {
            foreach (var seat in brain.Site("cafe").Slots)
            {
                if (diners.Count >= 10) break;
                var id = seat.ResidentId;
                if (!diners.ContainsKey(id) && !RecentlyAte(id) && brain.JoinMeal(id)) diners.Add(id, false);
            }
        }
        for (var i = 0; i < 3 && diners.Count < 10; i++)
        {
            var guest = town.Schedule.NearbyResident(new(-6, 36), meal: true,
                invitation: dinner ? RoutineKind.Dinner : RoutineKind.Lunch);
            if (guest is null) break;
            var id = guest.Id;
            var working = brain.CurrentGoal(id) == "shift-" + id;
            var answer = brain.MealInvitation(id, dinner, wet);
            if (answer is null) break;
            if (answer != "decline" && brain.Meal(id, answer, dinner)) diners.Add(id, working);
        }
    }

    /// <summary>
    /// Finds a walking customer for the bulletin to follow until service is visible.
    /// </summary>
    /// <param name="wet">Whether customers are heading indoors because of rain.</param>
    /// <returns>The nearest approaching diner’s ID, or <see langword="null"/> to frame the meal location.</returns>
    internal int? ApproachingMeal(bool wet)
    {
        // A visit during the walk to a meal should show a real customer. Once
        // service starts, frame the tables, or the diner entrance in the rain.
        if (!wet && town.Brain.Site("cafe").Occupancy > 0) return null;
        var door = new Point(-.5, 34.9);
        var patio = new Point(-9, 35.65);
        int? guest = null;
        var best = double.MaxValue;
        foreach (var id in diners.Keys)
        {
            if (id >= town.Population) continue;
            var n = town.Resident(id);
            if (wet && n.Position.Distance(door) < 1.6 && n.VisitStage.Length > 0) return null;
            if (n.VehicleId.HasValue || n.VisitStage == "inside") continue;
            var distance = n.Position.Distance(wet ? door : patio);
            if (distance < best) { guest = id; best = distance; }
        }
        return guest;
    }

    /// <summary>
    /// Alternates a server between kitchen and patio tables, moving service indoors in rain.
    /// </summary>
    /// <param name="d">The meal assignment tracking the service hour, tray and next stop.</param>
    /// <param name="n">The resident serving the meal.</param>
    /// <param name="h">The current town time in fractional hours on the 24-hour clock.</param>
    /// <param name="wet">Whether the server should work inside the diner.</param>
    /// <param name="at">Whether the resident has reached the current target.</param>
    /// <param name="age">Simulation seconds since reaching the current target, or zero before arrival.</param>
    /// <returns><see langword="true"/> while the assigned meal window is open.</returns>
    internal bool Direct(Appointment d, Resident n, double h, bool wet, bool at, double age)
    {
        if (!MealWindow(h, d.MealHour)) return false;
        var title = d.MealHour == 18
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
        return town.Schedule.DirectToMark(d, n, title, at);
    }
}
