namespace Americana.Simulation;

public sealed partial class TownSimulation
{
    // Coordinates are the incident site or a fallback for actor anchors. The camera
    // resolves moving subjects again on the simulation owner when accepting a visit.
    public sealed record LiveMoment(string Id, string Kind, string Title, double X, double Z,
        int? Car = null, int? Person = null, int? Partner = null);
    public sealed record MomentVisit(string Kind, string Title, string Detail, double X, double Z,
        bool TownEvent, double? Facing, double? Height = null);

    private LiveMoment[] Moments()
    {
        var items = new List<LiveMoment>();
        foreach (var e in intelligence!.Events)
        {
            if (e.Resolved || e.Expires <= elapsed) continue;
            if (e.Kind is "fight" or "arrest")
            {
                var focus = PoliceTarget(e);
                items.Add(new(e.Id, e.Kind, focus.Title, focus.Position.X, focus.Position.Z, focus.Car, focus.Person, focus.Partner));
                continue;
            }
            var vehicle = e.Kind is "emergency" or "breakdown" or "congestion" && e.TargetId is int id && id >= 0 &&
                id < traffic && !cars[id].Pending ? e.TargetId : null;
            var position = vehicle is int index ? cars[index].Position : new Point(e.X, e.Z);
            items.Add(new(e.Id, e.Kind, EventTitle(e), position.X, position.Z, vehicle));
        }
        foreach (var scene in localIncidents.Values)
            if (!scene.Resolved) items.Add(new(scene.Id, scene.Kind, scene.Title, scene.X, scene.Z));
        DayMoments(items);
        BalconyMoments(items);
        if (AtService()) items.Add(new($"pump/{serviceCar}/{fillingSince:R}", "fuel", "Full service at Miller’s",
            pumpStand.X, pumpStand.Z, serviceCar, Mechanic));
        for (int id = 0; id < population; id++)
        {
            var n = neighbors[id];
            if (n.Walking || n.VehicleId.HasValue || n.VisitStage.Length != 0) continue;
            var intent = intelligence.GetCurrentIntent(id);
            if (intent.Activity == "conversation" && intent.PartnerId is int other && other > id && other < population &&
                intelligence.GetCurrentIntent(other).PartnerId == id)
                items.Add(new($"chat/{id}/{other}/{intent.CommitmentUntil:R}", "chat", "A sidewalk conversation", 0, 0, Person: id, Partner: other));
            if (intent.Activity == "recess" || intelligence.ActiveSlot(id) is not { } slot) continue;
            var kind = intent.Gesture;
            var title = kind switch
            {
                "reading" when intelligence.GetCarriedItem(id) == "newspaper" => "Reading the Daily News",
                "reading" => "A book in the park",
                "drinking" => "Coffee at Zofia’s",
                "eating" => !slot.Id.StartsWith("cafe-") ? "A snack in the park" :
                    ClockHour is >= 17 and < 20 ? "Dinner on the patio" : "Lunch on the patio",
                "talking" when slot.Id.StartsWith("bench-") => "A chat on the bench",
                "swing" => "Taking a turn on the swing",
                "slide" => "Down the slide",
                "sandbox" => "Building in the sand",
                "catch" => "A game of catch",
                "hopscotch" => "Taking turns at hopscotch",
                _ => null
            };
            if (title is null) continue;
            var partner = intelligence.PlayPartner(id);
            if (partner is int peer && (peer < id || peer >= population || intelligence.PlayPartner(peer) != id)) continue;
            items.Add(new($"activity/{id}/{slot.Id}/{kind}/{partner}/{intent.CommitmentUntil:R}", kind, title, slot.X, slot.Z,
                Person: id, Partner: partner));
        }
        return items.ToArray();
    }

    private bool AtService() => serviceCar >= 0 && StationOpen && fillingSince >= 0 && AtPump(cars[serviceCar]);

    // Runs on the same serialized command queue as Advance. Never pause on stale input.
    public MomentVisit? PauseForMoment(string id)
    {
        if (intelligence is null || Moments().FirstOrDefault(m => m.Id == id) is not { } item) return null;
        var target = new Point(item.X, item.Z);
        var detail = "";
        if (item.Car is int carId)
        {
            var car = cars[carId];
            target = car.Position;
            if (car.Id == Wagon) detail = "Police wagon · " + car.Status;
            else if (car.OwnerId >= 0) detail = neighbors[car.OwnerId].Name + " · " + car.Status;
        }
        if (item.Person is int personId)
        {
            var person = neighbors[personId];
            if (item.Car == Wagon) detail = person.Name + " · " + cars[Wagon].Status;
            else if (item.Car is not null) detail = $"{person.Name} is serving {neighbors[cars[item.Car.Value].OwnerId].Name}.";
            else
            {
                target = person.Position;
                detail = person.Name;
                if (item.Kind == "stagger") detail += " · " + intelligence.GetCurrentIntent(personId).Narrative;
                if (item.Partner is int other)
                {
                    detail += " and " + neighbors[other].Name;
                    target = (target + neighbors[other].Position) * .5;
                }
            }
        }
        if (performances.TryGetValue(item.Kind, out var show) && show.Id == id)
        {
            var info = Saturday.First(s => s.Kind == item.Kind);
            detail = item.Kind switch
            {
                "lunch" or "dinner" when detail.Length > 0 => $"{detail} is on the way to {info.Where}.",
                "lunch" or "dinner" when Wet => info.Where + " · Indoor service",
                "recess" => "Kamila’s pupils walk to Iza’s Playground for an hour of games, then return to class.",
                "bijou" => "The usher tears each ticket as the line moves under the marquee. Balcony seats are 35¢.",
                "nightowl" => "Live piano and dancing until 2 AM.",
                BarClosing => "Last call is over. Watch the guests file out and start their walks home.",
                "produce" or "provisions" or "liquor" => DeliveryDetail(item.Kind),
                "strays" => Wet ? "Two cats and two dogs are sheltering under the laundry roof." :
                    "Watch for a swat by the tubs and a chase through the side gate.",
                "edition" => info.Where + " · Printing and bundling the morning papers",
                "garden" => info.Where + " · Watering cabbages and picking tomatoes for the diner",
                "concert" => info.Where + " · Trumpet, trombone, clarinet and snare drum",
                _ => info.Where + (detail.Length > 0 ? " · " + detail : "")
            };
        }
        if (item.Kind == "train" && MailHours)
        {
            detail = duties.GetValueOrDefault(nightClerk)?.Pose == "nightmail"
                ? $"{neighbors[nightClerk].Name} is sorting the first bundles of letters under the platform roof."
                : "Under the lights at Maplewood Station, the mail train makes its overnight stop.";
        }
        if (item.Kind == "gathering" && gatherings.Find(g => g.Incident?.Id == id) is { } group)
            detail = string.Join(", ", group.Members.Where(m => m.Arrived).Select(m => neighbors[m.Id].Name));
        if (detail.Length == 0 && intelligence.Events.FirstOrDefault(e => e.Id == id) is { } incident)
            detail = $"{incident.KnownBy} informed · Started {(int)Math.Max(0, elapsed - incident.Started)}s ago";
        if (item.Kind is "fire" or "accident") detail = item.Title;
        double? height = null;
        paused = true;
        double? facing = item.Person is int subject && item.Partner is null && item.Car is null
            ? neighbors[subject].Yaw : null;
        if (item.Kind == "train" && MailHours) height = 2.14;
        if (item.Kind == "balcony" && item.Person is int tenant && BalconyPose(neighbors[tenant]) is { } rail)
        {
            target = new(rail.X, rail.Z);
            height = homes[tenant].Rail == 0 ? 5.4 : 11.4;
            facing = rail.Yaw;
            detail += " · " + intelligence.Residents[tenant].Home.Name;
        }
        // Look over a shopkeeper's shoulder toward the sign, or from the
        // curb toward the inspector. The renderer checks for blocking walls.
        if (item.Kind is "opening" or "closing") facing += Math.PI;
        if (item.Kind is "bijou" or "nightowl" or "edition" or "strays" or BarClosing) facing = 0;
        if (item.Kind is "produce" or "provisions" or "liquor") facing = .59;
        if (item.Kind == "breakdown" && item.Car is int broken) facing = cars[broken].Yaw - Math.PI / 2;
        return new(item.Kind, item.Title, detail, target.X, target.Z,
            item.Id.StartsWith("event-", StringComparison.Ordinal), facing, height);
    }
}
