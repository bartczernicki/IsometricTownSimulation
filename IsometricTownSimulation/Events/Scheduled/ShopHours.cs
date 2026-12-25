using IsometricTownSimulation.Activities;
using IsometricTownSimulation.Employment;
using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Residents;
using static IsometricTownSimulation.TownSimulation;

namespace IsometricTownSimulation.Events.Scheduled;

/// <summary>
/// Schedules staff to unlock and close each shop. Owners open their own doors,
/// and other shops prefer the morning key holder when it is time to lock up.
/// </summary>
internal sealed class ShopHours(TownSimulation town)
{
    private static readonly string[] ShopDoors =
        ["bakery", "diner", "gas", "hardware", "barber", "pharmacy", "books", "theater", "market", "cooperative"];

    // Remember each shop's last key holder so the same employee can close up if available.
    private readonly Dictionary<string, int> keepers = [];

    internal void Reset() => keepers.Clear();

    /// <summary>
    /// Assigns employees to open shops without an owner and to close shops at day's end,
    /// preferring the previous key holder when available.
    /// </summary>
    /// <param name="brain">The controller that supplies shop hours, locations and workplace IDs.</param>
    /// <param name="h">The current town time in fractional hours on the 24-hour clock.</param>
    internal void Plan(IntelligenceWorld brain, double h)
    {
        var lead = town.Schedule.TravelLead(45);
        foreach (var id in ShopDoors)
        {
            var store = brain.Site(id);
            void Shift(string kind, double at)
            {
                if (!town.Program.Enter(kind + "/" + id, h >= at - lead && h < at + .5)) return;
                var entry = new Point(store.X, store.Z);
                var door = town.NearestEntrance(entry);
                // Give the keys to a member of the actual staff. Prefer the
                // same keeper at closing if they can get back to the door.
                var keeper = town.Schedule.NearbyResident(entry, workplace: store.PlaceId,
                    preferred: keepers.GetValueOrDefault(id, -1), mandatory: true);
                if (keeper is null) return;
                keepers[id] = keeper.Id;
                var outwards = door.Outward;
                var target = door.Position + outwards * .92 + new Point(outwards.Z, -outwards.X) * .64;
                town.Schedule.Book(keeper, kind, id, target, DecisionType.ScheduledObligation,
                    new("Shop hours", kind == "opening" ? $"Unlock {store.Name} for the day." : $"Close {store.Name} for the day.",
                        at, (at + .5) % 24, Eligibility: "Available employee of the shop"), Math.Atan2(-outwards.X, -outwards.Z));
            }
            if (!TownStaff.HasOwner(id, town.Population)) Shift("opening", store.Opens);
            Shift("closing", store.Closes);
        }
    }

    /// <summary>
    /// Times an owner's unlocking gesture during the final moments before a shift.
    /// </summary>
    /// <param name="d">The work appointment whose pose and progress may change.</param>
    /// <param name="h">The current town time in fractional hours on the 24-hour clock.</param>
    /// <param name="start">The shift start in fractional town hours.</param>
    /// <param name="name">The shop name to include in the activity description.</param>
    /// <returns>The description of waiting for work or unlocking the door.</returns>
    internal static string OwnerAtDoor(Appointment d, double h, double start, string name)
    {
        if (d.Kind != "shopkeeper" || h < start - 6 * TownHoursPerSecond)
            return $"Waiting to start the shift at {name}.";
        d.Pose = "opening";
        d.Progress = Math.Clamp(1 - (start - h) / (6 * TownHoursPerSecond), 0, 1);
        return $"Unlocking {name} to get ready for the day.";
    }

    /// <summary>
    /// Guides a key holder to the shop and times the opening or closing gesture after arrival.
    /// </summary>
    /// <param name="d">The door assignment and shop ID.</param>
    /// <param name="n">The employee holding the keys.</param>
    /// <param name="h">The current town time in fractional hours on the 24-hour clock.</param>
    /// <param name="at">Whether the resident has reached the current target.</param>
    /// <param name="age">Simulation seconds since reaching the current target, or zero before arrival.</param>
    /// <returns><see langword="true"/> until the gesture finishes or the assignment expires.</returns>
    internal bool Direct(Appointment d, Resident n, double h, bool at, double age)
    {
        var shop = town.Brain.Site(d.Site);
        var opening = d.Kind == "opening";
        var edge = opening ? shop.Opens : shop.Closes;
        if (h < edge - town.Schedule.TravelLead(45) || h >= edge + .5 || town.Elapsed - d.Started > 145) return false;
        var title = (opening ? "Opening " : "Closing ") + shop.Name + ".";
        if (h < edge) d.Arrived = -1;
        else if (at)
        {
            if (age >= 7) return false;
            d.Pose = d.Kind;
            d.Progress = age / 7;
        }
        return town.Schedule.DirectToMark(d, n, title, at);
    }
}
