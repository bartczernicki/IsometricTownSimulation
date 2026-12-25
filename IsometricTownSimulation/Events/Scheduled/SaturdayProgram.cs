using IsometricTownSimulation.Activities;
using IsometricTownSimulation.Geometry;
using static IsometricTownSimulation.TownSimulation;

namespace IsometricTownSimulation.Events.Scheduled;

/// <summary>
/// Lists the Saturday scenes and tracks which time windows have already started.
/// Keeps each bulletin entry tied to the same occurrence as its participants move,
/// finish, or cancel because of rain.
/// </summary>
internal sealed class SaturdayProgram(TownSimulation town, BijouTheater bijou, Meals meals)
{
    internal static readonly DailyScene[] Scenes =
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

    // HashSet.Add returns true only for a new window key, so lunch starts once even if
    // the clock stays at noon. Removing the key when the window ends allows the next lunch.
    private readonly HashSet<string> windows = [];

    // Keep each scene's incident by kind so updates preserve its ID and start time.
    private readonly Dictionary<string, SocietyIncident> performances = [];
    private int occurrence;

    internal IReadOnlyCollection<SocietyIncident> Bulletin => performances.Values;
    internal SocietyIncident? Find(string kind) => performances.GetValueOrDefault(kind);
    internal bool IsResolved(string kind) => Find(kind)?.Resolved == true;
    internal void Remove(string kind) => performances.Remove(kind);

    internal void Reset()
    {
        windows.Clear();
        performances.Clear();
    }

    internal bool HasWindow(string key) => windows.Contains(key);
    internal void OpenWindow(string key) => windows.Add(key);
    internal void CloseWindow(string key) => windows.Remove(key);

    /// <summary>
    /// Records whether a scheduling window is open and rearms it when the window closes.
    /// </summary>
    /// <param name="key">The key identifying the activity or shift.</param>
    /// <param name="active">Whether the current time and conditions fall within the window.</param>
    /// <returns><see langword="true"/> only on the first active update after the window was closed.</returns>
    internal bool Enter(string key, bool active)
    {
        if (active) return windows.Add(key);
        windows.Remove(key);
        return false;
    }

    /// <summary>
    /// Creates a new bulletin occurrence once the truck and shopkeeper are ready to unload.
    /// </summary>
    /// <param name="kind">The scheduled delivery kind used to find its title.</param>
    /// <param name="position">The camera target between the truck and shop door.</param>
    internal void StartDelivery(string kind, Point position)
    {
        var show = Scenes.First(s => s.Kind == kind);
        performances[kind] = new($"event-day-{++occurrence}", kind, null, false, "", town.Elapsed,
            double.MaxValue, show.Title, position.X, position.Z);
    }

    /// <summary>
    /// Resolves the current delivery at the time of the last handoff.
    /// </summary>
    /// <param name="kind">The kind of the active delivery.</param>
    /// <param name="amount">The number of crates received, including the unit for the bulletin.</param>
    internal void FinishDelivery(string kind, string amount)
    {
        performances[kind] = performances[kind] with
        {
            Resolved = true, Expires = town.Elapsed, Resolution = $"{amount} delivered."
        };
    }

    /// <summary>
    /// Reconciles scheduled scenes with participant availability, weather and the clock.
    /// Preserves occurrence IDs as camera targets move and leaves deliveries to their trucks.
    /// </summary>
    /// <param name="h">The current town time in fractional hours on the 24-hour clock.</param>
    /// <param name="wet">Whether rain cancels outdoor activities and moves meals indoors.</param>
    /// <param name="refreshOnly"><see langword="true"/> to update existing occurrences without announcing new ones.</param>
    internal void Update(double h, bool wet, bool refreshOnly = false)
    {
        foreach (var show in Scenes)
        {
            // Deliveries follow their actual trucks and finish when the last crate is received.
            if (show.Kind is "produce" or "provisions" or "liquor") continue;
            performances.TryGetValue(show.Kind, out var prior);
            var closingCrowd = show.Kind == BarClosing && town.VenueVisits.ClosingCrowdAtDoor;
            var during = show.Includes(h) || show.Kind == "recess" && town.Schedule.Duties.Values.Any(d => d.Kind == "recess") ||
                show.Kind == BarClosing && (closingCrowd || prior != null && !town.VenueVisits.Tavern.IsOpen(h));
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
                "schoolrun" => town.Schedule.Duties.Values.FirstOrDefault(d => d.Actor < town.Population && d.Kind == "pupil" && !d.Inside &&
                    town.Resident(d.Actor).VisitStage != "inside" && (h >= 8 || town.Resident(d.Actor).Position.Distance(d.Target) > .4)),
                "recess" => town.Schedule.Duties.Values.FirstOrDefault(d => d.Kind == "recess" && d.Actor < town.Population && d.Pose.Length > 0)
                    ?? town.Schedule.Duties.Values.FirstOrDefault(d => d.Kind == "recess" && d.Actor < town.Population && town.Resident(d.Actor).VisitStage != "inside"),
                "dismissal" => town.Schedule.Duties.Values.FirstOrDefault(d => d.Actor < town.Population && d.Kind == "leaving" && !d.Inside &&
                    town.Resident(d.Actor).VisitStage != "inside" && town.Resident(d.Actor).Position.Distance(DailySchedule.SchoolGate) < 7),
                "bijou" => bijou.ActiveUsher(prior != null),
                "studio" => town.Schedule.Duties.Values.FirstOrDefault(d => d.Site == "studio" && d.Pose == "swingdance"),
                "nightowl" => town.Schedule.Duties.Values.FirstOrDefault(d => d.Actor < town.Population && d.Pose == "piano"),
                "edition" => town.Schedule.Duties.Values.FirstOrDefault(d => d.Actor < town.Population && d.Pose == "printing"),
                "garden" => town.Schedule.Duties.Values.FirstOrDefault(d => d.Actor < town.Population && d.Kind == "garden" && d.Pose.Length > 0),
                "concert" => town.Schedule.Duties.Values.FirstOrDefault(d => d.Actor < town.Population && d.Kind == "band" && d.Pose.Length > 0),
                _ => null
            };
            var person = show.Kind switch
            {
                "schoolrun" or "dismissal" or "recess" => actor?.Actor,
                "lunch" or "dinner" => meals.ApproachingMeal(wet),
                _ => null
            };
            var target = show.Kind switch
            {
                _ when person.HasValue => town.Resident(person.Value).Position,
                "concert" => DailySchedule.Bandstand,
                "bijou" => BijouTheater.BoxOffice,
                BarClosing => town.VenueVisits.Tavern.Doorstep,
                "strays" => Strays.WashYard,
                "garden" => VictoryGarden.Center,
                "nightowl" or "edition" or "studio" when actor?.Visit is { } v => v.Building.Center,
                "lunch" or "dinner" => wet ? new Point(-.5, 35.5) : new Point(-8, 36),
                _ => DailySchedule.SchoolGate
            };
            var available = show.Kind is "lunch" or "dinner"
                ? meals.HasGuests
                : show.Kind == "strays" || closingCrowd || actor is not null;
            if (prior is null && !available && !cancelled) continue;
            var live = prior ?? new SocietyIncident($"event-day-{++occurrence}", show.Kind, null, false, "",
                town.Elapsed, double.MaxValue, show.Title);
            var finished = cancelled || !available;
            performances[show.Kind] = live with { X = target.X, Z = target.Z,
                TargetId = person,
                Resolved = finished, Resolution = cancelled ? "Cancelled because of rain." :
                    !finished ? "" : show.Kind == BarClosing ? "The guests cleared the bar." : "Finished" };
        }
    }
}
