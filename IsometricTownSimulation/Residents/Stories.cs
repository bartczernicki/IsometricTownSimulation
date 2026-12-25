using IsometricTownSimulation.Activities;
using IsometricTownSimulation.Employment;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Transportation.Commuting;

namespace IsometricTownSimulation.Residents;

/// <summary>
/// Records outings and explains each resident's current plans, work, home life, and social encounters.
/// </summary>
internal sealed class Stories(TownSimulation town)
{
    /// <summary>
    /// Records a performed activity and any companion, applies its effect on needs,
    /// and marks the appointment so the scheduler can avoid recording it twice.
    /// </summary>
    /// <param name="brain">Decision model that stores the memory and adjusts the resident’s needs.</param>
    /// <param name="d">Attended appointment with a recognizable pose or a film being watched inside the theater.</param>
    internal void RememberOuting(IntelligenceWorld brain, Appointment d)
    {
        var watching = d.Kind == "moviegoer" && d.Inside && town.Residents[d.Actor].VisitStage == "inside";
        if (!watching && d.Pose.Length == 0) return;
        var task = watching ? "film" : d.Pose;
        int? companion = null;
        if (task is "supper" or "swingdance")
            foreach (var other in town.Schedule.Duties.Values)
                if (other.Site == d.Site && other.Slot == (d.Slot ^ 1) && other.Pose == task &&
                    other.Actor < town.Population && town.Residents[other.Actor].VisitStage == "inside")
                {
                    companion = other.Actor;
                    break;
                }

        var with = companion is int id ? " with " + brain.Residents[id].Name : "";
        var text = task switch
        {
            "supper" => $"Had a late supper{with} at Ott’s Bar.",
            "swingdance" when d.Site == "studio" => $"Practiced swing steps{with} at the dance studio.",
            "swingdance" => $"Danced{with} to the piano at Ott’s Bar.",
            "toast" => "Raised a glass at Ott’s Bar.",
            "piano" => "Played boogie-woogie at Ott’s Bar.",
            "bartender" => "Tended the bar at Ott’s Bar.",
            "barsetup" => "Polished the glasses before opening Ott’s Bar.",
            "barclean" => "Cleaned up after last call at Ott’s Bar.",
            "stocking" => "Set out the morning produce at Parker’s.",
            "arranging" => "Prepared Harris Hardware for the first customers.",
            "breakfast" => "Prepared breakfast at Zofia’s Diner.",
            "sorting" => "Sorted the morning mail at Maplewood Post.",
            "nightmail" => "Sorted the overnight mail from Chicago.",
            "film" => "Caught the Saturday feature at the Bijou.",
            "typing" => "Typed up a story at the Daily News.",
            "printing" => "Ran the printing press at the Daily News.",
            "bundling" => "Tied bundles of papers for the morning deliveries.",
            "watering" => "Watered the cabbages at Maple Court.",
            "harvest" => "Picked tomatoes for Zofia’s Diner.",
            "drum" or "trombone" or "trumpet" or "clarinet" => "Played in the municipal band on the square.",
            "applause" => "Heard the municipal band play on the square.",
            _ => null
        };
        if (text == null) return;
        NeedDelta benefit = task switch
        {
            "supper" => new(Hunger: -.55, Social: -.3),
            "swingdance" or "toast" => new(Social: -.4, Stimulation: -.25),
            "film" or "applause" => new(Stimulation: -.55),
            _ => new(WorkObligation: -.35, Stimulation: -.15)
        };
        brain.RecallSaturday(d.Actor, text, benefit, companion);
        d.Remembered = true;
    }

    /// <summary>
    /// Describes the resident’s usual home routine, rounding scheduled times to the nearest quarter hour.
    /// </summary>
    /// <param name="id">Resident ID used to select the household and any special shift.</param>
    /// <returns>A description of the usual routine, which may differ from the current day’s activities.</returns>
    internal string HomeRoutine(int id)
    {
        // These are the resident's usual hours. A late shift, an errand or an
        // unfinished crossing may keep their window dark past the return time.
        static string About(double hour)
        {
            var time = TimeOnly.MinValue.AddMinutes(Math.Round(hour * 4) * 15);
            return time.ToString(time.Minute == 0 ? "h\u00a0tt" : "h:mm\u00a0tt", System.Globalization.CultureInfo.InvariantCulture);
        }
        var resident = town.Brain.Residents[id];
        var first = resident.Name.Split(' ', 2)[0];
        if (id == TownStaff.Publican)
            return $"{first} closes up at 3:30 AM, sleeps through the morning and leaves for Ott’s Bar at 3 PM.";
        var home = town.Homes.Households[id];
        if (home.Return >= 36)
            return $"{first} is one of the few neighbors still out when the rest of the block goes dark.";
        if (resident.Appearance!.Category == "child")
            return $"{first} is usually home by {About(home.Return)}. Lights out around {About(home.Bed)}, then up again at {About(home.Rise)}.";
        if (home.Bed >= 24)
            return $"{first} keeps late hours. Even on a quiet night, the bedside lamp often stays on until {About(home.Bed)}.";
        var evening = (id % 3) switch
        {
            0 => "reads by the window",
            1 => "listens to the radio",
            _ => "enjoys a quiet evening at home"
        };
        return $"{first} usually {evening} before bed around {About(home.Bed)}. The lamp comes back on around {About(home.Rise)}.";
    }

    /// <summary>Adds the resident’s current commute, assignment, or visit to an inspection report.</summary>
    /// <param name="id">Resident whose active intent determines the story.</param>
    /// <param name="report">Base report from the decision model.</param>
    /// <returns>A report with updated activity details, or the original report if no story applies.</returns>
    internal InspectorReport PersonalStory(int id, InspectorReport report)
    {
        var person = town.Residents[id];
        var activity = town.Brain.GetCurrentIntent(id);
        if (town.Homes.Households[id].Commute is { } commute && ReferenceEquals(commute.Intent, activity))
        {
            var resident = town.Brain.Residents[id];
            var destination = commute.Phase == CommutePhase.Returning ? resident.Home : resident.Workplace;
            var doing = commute.Phase switch
            {
                CommutePhase.Working => "At work",
                _ when activity.Inside => person.State,
                _ when activity.VehicleId is null => "On foot",
                _ when activity.VehicleId is int vehicle && town.Cars[vehicle].Kind == "bicycle" =>
                    person.VehicleId.HasValue ? "Cycling" : "Walking to the rack",
                _ => person.VehicleId.HasValue ? "Driving" : "Walking to the car"
            };
            return report with { Behavior = doing, Destination = destination.Name, StoryReason = activity.Narrative };
        }
        var heading = activity.Activity switch
        {
            "evening" => activity.Gesture switch
            {
                "sleeping" => "Asleep",
                "waking" => "Starting the day",
                "balcony" => "On the balcony",
                "settling" => "Just home",
                "relaxing" => "At home",
                _ => "Walking home"
            },
            "tavern" => activity.Gesture switch
            {
                "bartender" => "Behind the bar",
                "barsetup" => "Opening Ott’s Bar",
                "barclean" => "Cleaning after last call",
                "piano" => "At the piano",
                "toast" => "At the counter",
                "supper" => "At supper",
                "swingdance" => "On the dance floor",
                _ => person.VisitStage == "inside" ? "In the aisle" : "On foot"
            },
            "nightwalk" => activity.Gesture switch
            {
                "sick" => "Sick at the curb",
                "recover" => "Catching a breath",
                "steady" => "Steadying up",
                "collapse" => "Losing balance",
                "passedout" => "Passed out on the sidewalk",
                "sittingup" => "Waking up on the sidewalk",
                "stagger" => "Unsteady on foot",
                _ => "Walking home"
            },
            "press" => activity.Gesture switch
            {
                "typing" => "At the typewriter",
                "printing" => "At the printing press",
                "bundling" => "At the packing table",
                _ => "On foot"
            },
            "nightpost" => "Night shift",
            "daypost" => activity.Gesture == "sorting" ? "Sorting the mail" : "Neighborhood mail route",
            "shopkeeper" => activity.Gesture == "worker" ? "Serving customers" : "Preparing to open",
            "usher" => "On the door",
            "moviegoer" => person.VisitStage == "inside" ? "At the pictures" : "In line for the show",
            "garden" => "Victory garden",
            "pupil" => person.VisitStage == "inside" ? "In class" : "School walk",
            "recess" => "School recess",
            "escort" => "School walk",
            "leaving" or "pickup" => "School dismissal",
            "server" => town.Schedule.Duties.GetValueOrDefault(id)?.MealHour == 18 ? "Dinner service" : "Lunch service",
            "opening" => "Opening up",
            "closing" => "Closing time",
            "audience" => "In the audience",
            "gathering" => activity.Gesture switch
            {
                "speaking" => "Telling a story",
                "listening" => "Listening to the neighbors",
                _ => "Joining a gathering"
            },
            "band" => "Municipal band",
            _ => null
        };
        if (heading is null) return report;
        var place = activity.Activity switch
        {
            "evening" or "nightwalk" => town.Brain.Residents[id].Home.Name,
            "garden" => "Maple Court",
            _ => report.Destination
        };
        if (activity.Activity == "nightwalk" || activity.Gesture == "toast")
            return report with { Behavior = heading, Destination = place, StoryReason = activity.Narrative };
        return report with { Behavior = heading, Destination = place };
    }
}
