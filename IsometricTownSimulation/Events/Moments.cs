using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Services.Fuel;
using IsometricTownSimulation.Services.Police;
using static IsometricTownSimulation.TownSimulation;

namespace IsometricTownSimulation.Events;

/// <summary>
/// Collects live scenes for the bulletin and pauses the town at a selected scene's current location.
/// </summary>
internal sealed class Moments(TownSimulation town)
{
    /// <summary>
    /// Collects live incidents, scheduled scenes and resident activities for the bulletin.
    /// Paired conversations and games contribute one entry per pair.
    /// </summary>
    /// <returns>Current scenes with the identifiers needed to locate them again.</returns>
    internal LiveMoment[] Capture()
    {
        var items = new List<LiveMoment>();
        foreach (var e in town.Brain.Events)
        {
            if (e.Resolved || e.Expires <= town.Elapsed) continue;
            if (e.Kind is "fight" or "arrest")
            {
                var focus = town.Police.PoliceTarget(e);
                items.Add(new(e.Id, e.Kind, focus.Title, focus.Position.X, focus.Position.Z, focus.Car, focus.Person, focus.Partner));
                continue;
            }
            var vehicle = e.Kind is "emergency" or "breakdown" or "congestion" && e.TargetId is int id && id >= 0 &&
                id < town.Traffic && !town.Cars[id].Pending ? e.TargetId : null;
            var position = vehicle is int index ? town.Cars[index].Position : new Point(e.X, e.Z);
            items.Add(new(e.Id, e.Kind, town.Society.EventTitle(e), position.X, position.Z, vehicle));
        }
        foreach (var scene in town.Events.Incidents.Bulletin)
            if (!scene.Resolved) items.Add(new(scene.Id, scene.Kind, scene.Title, scene.X, scene.Z));
        town.Schedule.DayMoments(items);
        town.Homes.BalconyMoments(items);
        if (AtService()) items.Add(new($"pump/{town.Fuel.VehicleId}/{town.Fuel.FillingSince:R}", "fuel", "Full service at Miller’s",
            town.Fuel.PumpStand.X, town.Fuel.PumpStand.Z, town.Fuel.VehicleId, FuelService.Mechanic));
        for (int id = 0; id < town.Population; id++)
        {
            var n = town.Residents[id];
            if (n.Walking || n.VehicleId.HasValue || n.VisitStage.Length != 0) continue;
            var intent = town.Brain.GetCurrentIntent(id);
            if (intent.Activity == "conversation" && intent.PartnerId is int other && other > id && other < town.Population &&
                town.Brain.GetCurrentIntent(other).PartnerId == id)
                items.Add(new($"chat/{id}/{other}/{intent.CommitmentUntil:R}", "chat", "A sidewalk conversation", 0, 0, Person: id, Partner: other));
            if (intent.Activity == "recess" || town.Brain.ActiveSlot(id) is not { Viewing: false } slot) continue;
            var kind = intent.Gesture;
            var title = kind switch
            {
                "reading" when town.Brain.GetCarriedItem(id) == "newspaper" => "Reading the Daily News",
                "reading" => "A book in the park",
                "drinking" => "Coffee at Zofia’s",
                "eating" => !slot.Id.StartsWith("cafe-") ? "A snack in the park" :
                    town.ClockHour is >= 17 and < 20 ? "Dinner on the patio" : "Lunch on the patio",
                "talking" when slot.Id.StartsWith("bench-") => "A chat on the bench",
                "swing" => "Taking a turn on the swing",
                "slide" => "Down the slide",
                "sandbox" => "Building in the sand",
                "catch" => "A game of catch",
                "hopscotch" => "Taking turns at hopscotch",
                _ => null
            };
            if (title is null) continue;
            var partner = town.Brain.PlayPartner(id);
            if (partner is int peer && (peer < id || peer >= town.Population || town.Brain.PlayPartner(peer) != id)) continue;
            items.Add(new($"activity/{id}/{slot.Id}/{kind}/{partner}/{intent.CommitmentUntil:R}", kind, title, slot.X, slot.Z,
                Person: id, Partner: partner));
        }
        return items.ToArray();
    }

    private bool AtService() => town.Fuel.VehicleId >= 0 && town.Fuel.StationOpen && town.Fuel.FillingSince >= 0 && town.Fuel.AtPump(town.Cars[town.Fuel.VehicleId]);

    /// <summary>
    /// Rechecks a moment on the same command queue as the simulation step and pauses only if the scene is still live.
    /// </summary>
    /// <param name="id">The moment ID from a previous bulletin capture.</param>
    /// <returns>The current camera target and scene details, or <see langword="null"/> if the scene is unavailable.</returns>
    internal MomentVisit? PauseForMoment(string id)
    {
        if (town.Intelligence is null || Capture().FirstOrDefault(m => m.Id == id) is not { } item) return null;
        var target = new Point(item.X, item.Z);
        var detail = "";
        if (item.Car is int carId)
        {
            var car = town.Cars[carId];
            target = car.Position;
            if (car.Id == PoliceDispatch.Wagon) detail = "Police wagon · " + car.Status;
            else if (car.OwnerId >= 0) detail = town.Residents[car.OwnerId].Name + " · " + car.Status;
        }
        if (item.Person is int personId)
        {
            var person = town.Residents[personId];
            if (item.Car == PoliceDispatch.Wagon) detail = person.Name + " · " + town.Cars[PoliceDispatch.Wagon].Status;
            else if (item.Car is not null) detail = $"{person.Name} is serving {town.Residents[town.Cars[item.Car.Value].OwnerId].Name}.";
            else
            {
                target = person.Position;
                detail = person.Name;
                if (item.Kind == "stagger") detail += " · " + town.Brain.GetCurrentIntent(personId).Narrative;
                if (item.Partner is int other)
                {
                    detail += " and " + town.Residents[other].Name;
                    target = (target + town.Residents[other].Position) * .5;
                }
            }
        }
        if (town.Program.Find(item.Kind) is { } show && show.Id == id)
        {
            var info = Saturday.First(s => s.Kind == item.Kind);
            detail = item.Kind switch
            {
                "lunch" or "dinner" when detail.Length > 0 => $"{detail} is on the way to {info.Where}.",
                "lunch" or "dinner" when town.Schedule.Wet => info.Where + " · Indoor service",
                "recess" => "Kamila’s pupils walk to Iza’s Playground for an hour of games, then return to class.",
                "bijou" => "The usher tears each ticket as the line moves under the marquee. Balcony seats are 35¢.",
                "nightowl" => "Live piano and dancing until 2 AM.",
                BarClosing => "Last call is over. Watch the guests file out and start their walks home.",
                "produce" or "provisions" or "liquor" => town.Scheduled.Deliveries.DeliveryDetail(item.Kind),
                "strays" => town.Schedule.Wet ? "Two cats and two dogs are sheltering under the laundry roof." :
                    "Watch for a swat by the tubs and a chase through the side gate.",
                "edition" => info.Where + " · Printing and bundling the morning papers",
                "garden" => info.Where + " · Watering cabbages and picking tomatoes for the diner",
                "concert" => info.Where + " · Trumpet, trombone, clarinet and snare drum",
                _ => info.Where + (detail.Length > 0 ? " · " + detail : "")
            };
        }
        if (item.Kind == "train" && town.Scheduled.Mail.MailHours)
        {
            detail = town.Schedule.Duties.GetValueOrDefault(town.Scheduled.Mail.NightClerk)?.Pose == "nightmail"
                ? $"{town.Residents[town.Scheduled.Mail.NightClerk].Name} is sorting the first bundles of letters under the platform roof."
                : "Under the lights at Maplewood Station, the mail train makes its overnight stop.";
        }
        if (item.Kind == "gathering" && town.Events.Gatherings.FindByIncident(id) is { } group)
            detail = string.Join(", ", group.Members.Where(m => m.Arrived).Select(m => town.Residents[m.Id].Name));
        if (detail.Length == 0 && town.Brain.Events.FirstOrDefault(e => e.Id == id) is { } incident)
            detail = $"{incident.KnownBy} informed · Started {(int)Math.Max(0, town.Elapsed - incident.Started)}s ago";
        if (item.Kind is "fire" or "accident") detail = item.Title;
        double? height = null;
        town.Pause();
        double? facing = item.Person is int subject && item.Partner is null && item.Car is null
            ? town.Residents[subject].Yaw : null;
        if (item.Kind == "train" && town.Scheduled.Mail.MailHours) height = 2.14;
        if (item.Kind == "balcony" && item.Person is int tenant && town.Homes.BalconyPose(town.Residents[tenant]) is { } rail)
        {
            target = new(rail.X, rail.Z);
            height = town.Homes.Households[tenant].Rail == 0 ? 5.4 : 11.4;
            facing = rail.Yaw;
            detail += " · " + town.Brain.Residents[tenant].Home.Name;
        }
        // Look over a shopkeeper's shoulder toward the sign, or from the
        // curb toward the inspector. The renderer checks for blocking walls.
        if (item.Kind is "opening" or "closing") facing += Math.PI;
        if (item.Kind is "bijou" or "nightowl" or "edition" or "strays" or BarClosing) facing = 0;
        if (item.Kind is "produce" or "provisions" or "liquor") facing = .59;
        if (item.Kind == "breakdown" && item.Car is int broken) facing = town.Cars[broken].Yaw - Math.PI / 2;
        return new(item.Kind, item.Title, detail, target.X, target.Z,
            item.Id.StartsWith("event-", StringComparison.Ordinal), facing, height);
    }
}
