using Americana.Simulation.Intelligence;

namespace Americana.Simulation;

public sealed partial record TownLayout
{
    // Local coordinates are shared by the joiner placing each stool in the
    // scene and the pedestrian controller walking its occupant through the room.
    public sealed record Station(string Task, double X, double Z, double Yaw);
    public IReadOnlyList<Station> Tavern => Club;
    public IReadOnlyList<Station> Press => Newsroom;
    internal static readonly Station[] Club =
    [
        new("bartender", -2.95, -1.54, 0),
        new("piano", 4.4, -.91, Math.PI),
        new("toast", -3.54, .37, Math.PI), new("toast", -2.26, .37, Math.PI),
        new("supper", 3.06, .98, Math.PI / 2), new("supper", 4.76, .98, -Math.PI / 2),
        new("toast", -4.82, .37, Math.PI), new("toast", -.98, .37, Math.PI),
        new("supper", .92, -1.12, Math.PI / 2), new("supper", 2.62, -1.12, -Math.PI / 2),
        new("swingdance", 1.08, .98, Math.PI / 2), new("swingdance", 2.04, .98, -Math.PI / 2)
    ];
    internal static readonly Station[] Studio =
    [
        new("swingdance", -3.5, 1, Math.PI/2), new("swingdance", -2.5, 1, -Math.PI/2),
        new("swingdance", 2.5, 1, Math.PI/2), new("swingdance", 3.5, 1, -Math.PI/2),
        new("swingdance", -.5, 4, Math.PI/2), new("swingdance", .5, 4, -Math.PI/2)
    ];
    internal static readonly Station[] Newsroom =
    [
        new("printing", -3.51, .39, Math.PI),
        new("bundling", -1.67, 1.19, Math.PI),
        new("typing", 1.92, -1.64, 0),
        new("typing", 3.69, -1.64, 0),
        new("bundling", 3.94, 1.12, Math.PI)
    ];
}

public sealed partial class TownSimulation
{
    internal const string BarClosing = "barclose";
    private const int BarCloseHour = 2;
    private const string Club = "tavern", Newsroom = "press";
    private sealed class Venue(string id, TownLayout.Station[] stations, int open, int close)
    {
        private readonly DistrictSite entry = TownLayout.CompactSites.Single(s => s.Id == id);
        public readonly string Id = id;
        public readonly TownLayout.Station[] Stations = stations;
        public readonly int Open = open, Close = close;
        public Point Center => new(entry.X, entry.Z + (Id == "studio" ? 1.1 : -2.6));
        public Point Doorstep => new(entry.X, entry.Z);
        public int Door;
        public bool IsOpen(double hour) => Open < Close ? hour >= Open && hour < Close : hour >= Open || hour < Close;
        public int StaffAndGuests(double h) => Id == "studio" ? (IsOpen(h) ? Stations.Length : 0) : Id == Newsroom
            ? (h is >= 4 and < 7 ? 5 : h is >= 7 and < 14 ? 3 : 0)
            : h switch
            {
                >= 17 and < 19 => 4,
                >= 19 and < 20 => 6,
                >= 20 and < 21 => 8,
                >= 21 or < 2 => 12,
                _ => 0
            };

        // The last leg is reversed at closing. These aisles go behind the
        // stools and around the ends of the counter, tables and printing press.
        public Point[] Route(int slot)
        {
            var station = Stations[slot];
            var center = Center;
            var start = center + new Point(0, 1.45);
            var end = center + new Point(station.X, station.Z);
            if (Id == "studio") return [center, new(end.X, center.Z), end];
            return station.Task switch
            {
                "bartender" => [start, center + new Point(0, -1.54), end],
                "piano" => [start, center + new Point(0, -.26), center + new Point(4.4, -.26), end],
                "supper" when station.Z < 0 => [start, center + new Point(0, -.28), center + new Point(station.X, -.28), end],
                "supper" => [start, center + new Point(0, 1.98), center + new Point(station.X, 1.98), end],
                "swingdance" => [start, center + new Point(station.X, 1.84), end],
                "printing" or "bundling" => [start, center + new Point(0, 1.95), center + new Point(station.X, 1.95), end],
                "typing" when station.X < 3 => [start, center + new Point(0, station.Z), end],
                "typing" => [start, center + new Point(0, 2), center + new Point(5, 2),
                    center + new Point(5, station.Z), end],
                _ => [start, new Point(end.X, start.Z), end]
            };
        }
    }

    private sealed class Visit(Venue venue, int slot)
    {
        public readonly Venue Building = venue;
        public readonly TownLayout.Station Station = venue.Stations[slot];
        public readonly Point[] Route = venue.Route(slot);
        public int Leg;
        public bool Leaving;
        public int Drinks;
        public bool? ClosingUnsteady;
        public bool StagedClosing;
        public double SleepDuration;
        public double ServedAt = -1, FinishedAt = -1, LeaveAt = -1;
    }

    private readonly Venue[] venues = [new(Club, TownLayout.Club, 17, BarCloseHour), new(Newsroom, TownLayout.Newsroom, 4, 14), new("studio", TownLayout.Studio, 14, 15)];
    private readonly Dictionary<int, double> lastNightOut = [];
    private readonly HashSet<int> closingGuests = [];
    private bool closingSeek, closingPlanned;

    private static bool ClosingWindow(double h) => h is >= BarCloseHour and < 2.5;
    private bool ClosingCrowdAtDoor => closingGuests.Any(id => id < population && neighbors[id].Node == venues[0].Door &&
        neighbors[id].VisitStage is "inside" or "exiting" or "retreating");

    private void SetUpVenues()
    {
        lastNightOut.Clear();
        closingSeek = closingPlanned = false;
        closingGuests.Clear();
        servingGuest = -1;
        pourStarted = -1;
        nightDepartures = nextMark = 0;
        curbMarks.Clear();
        foreach (var place in venues)
            place.Door = walks.Single(w => w.Entrance && w.Position == place.Doorstep).Id;
    }

    private Neighbor? ChooseVisitor(IntelligenceWorld brain, Venue place, bool staging = false)
    {
        // Keep children, on-duty responders and occupied cars out of the selection.
        // Prefer a nearby adult, a sociable patron, or an early riser on the press.
        Neighbor? best = null;
        var score = double.MaxValue;
        for (int id = 0; id < population; id++)
        {
            var n = neighbors[id];
            var home = homes[id];
            var r = brain.Residents[id];
            if (r.Appearance!.Category == "child" || r.Role is "postal" or "officer" or "mechanic" || TownStaff.Roster.ContainsKey(id) ||
                duties.ContainsKey(id) || diners.ContainsKey(id) || n.Crossing || inspections.ContainsKey(id) ||
                n.VehicleId.HasValue || n.VisitStage is "entering" or "exiting" or "retreating" ||
                home.Hangover || staging && (n.Walking || n.Path.Count != 0 || n.WaitingCrossing >= 0 ||
                    n.CourtesyPoint.HasValue || home.Commute?.Intent != null || IsRecoveryDuty(id) ||
                    IsPoliceDuty(id) || impact?.Person == n || OnRoad(n.Position)) ||
                home.Phase == HomePhase.Away && !brain.CanAttend(id) ||
                elapsed - lastNightOut.GetValueOrDefault(id, -1000) < 80) continue;
            var merit = n.Position.Distance(place.Doorstep);
            if (place.Id == Club)
            {
                if (home.Phase == HomePhase.Asleep) merit += 65;
                merit -= r.Personality.Extraversion * 8;
            }
            else merit += (home.Rise - 29) * 6;
            if (merit >= score) continue;
            score = merit;
            best = n;
        }
        return best;
    }

    private void CloseMissedVisits(IntelligenceWorld brain, double hour, bool stageClosing)
    {
        // Scrubbing time never completes a round or spends part of a walk.
        // Release the transient appointment so the new clock can place its guest.
        servingGuest = -1;
        pourStarted = -1;
        closingPlanned = false;
        closingGuests.Clear();
        performances.Remove(BarClosing);
        foreach (var d in duties.Values.Where(d => d.WalkHome != null).ToArray())
        {
            duties.Remove(d.Actor);
            if (ReferenceEquals(d.LastIntent, brain.GetCurrentIntent(d.Actor))) brain.ReleaseDuty(d.Actor);
        }
        foreach (var d in duties.Values.Where(d => d.Visit != null).ToArray())
        {
            var v = d.Visit!;
            if (v.Building.IsOpen(hour) && d.Slot < v.Building.StaffAndGuests(hour)) continue;
            var n = neighbors[d.Actor];
            if (stageClosing && v.Building.Id == Club && (IsClosingGuest(d) || v.Leaving))
            {
                v.StagedClosing = true;
                continue;
            }
            duties.Remove(n.Id);
            brain.ReleaseDuty(n.Id);
            if (n.Id < population && n.Node == v.Building.Door && n.VisitStage == "inside")
                ResumeDayOut(brain, n);
        }
    }

    private bool IsClosingGuest(Appointment d) => d.Actor < population && d.Site == Club && d.Slot >= 2 &&
        d.Visit is { Leaving: false } && neighbors[d.Actor] is { VisitStage: "inside" } n && n.Node == venues[0].Door &&
        intelligence!.Residents[d.Actor].Appearance!.Category != "child" && StillExpected(d);

    private void StageClosingCrowd(IntelligenceWorld brain)
    {
        var club = venues[0];
        var occupied = duties.Values.Where(d => d.Visit?.Building == club).Select(d => d.Slot).ToHashSet();
        for (var slot = 2; slot < club.Stations.Length; slot++)
        {
            if (occupied.Contains(slot)) continue;
            if (ChooseVisitor(brain, club, staging: true) is not { } guest) break;
            EndStay(brain, guest.Id);
            var duty = Book(guest, Club, Club, club.Doorstep, Math.PI, slot)!;
            var visit = duty.Visit = new(club, slot);
            ArriveDuringClockJump(guest, club.Door);
            visit.Leg = visit.Route.Length;
            guest.Position = visit.Route[^1];
            guest.Yaw = visit.Station.Yaw;
            duty.Arrived = elapsed;
        }
    }

    private int Demand(Venue place, double hour)
    {
        // The compositor and press operators need time to walk to work.
        if (dayCycle && place.Id == "studio" && hour is >= 13 and < 14) return place.Stations.Length;
        if (dayCycle && place.Id == Newsroom && hour is >= 3 and < 4) return 5;
        return place.StaffAndGuests(hour);
    }

    private void PlanNightlife(IntelligenceWorld brain, double hour, bool skipped, int firstNewResident, bool stageClosing)
    {
        var atClosing = ClosingWindow(hour);
        var started = Enter(BarClosing, atClosing);
        if (!atClosing && !ClosingCrowdAtDoor)
        {
            closingPlanned = false;
            closingGuests.Clear();
        }
        if (!closingPlanned && (stageClosing || started && !skipped && dayCycle))
        {
            if (stageClosing) StageClosingCrowd(brain);
            PlanClosingCrowd(stageClosing);
        }
        // A small population may have borrowed a bartender. Hand the single
        // counter station back to the owner when the population is restored.
        if (firstNewResident <= TownStaff.Publican && population > TownStaff.Publican &&
            duties.Values.FirstOrDefault(d => d.Site == Club && d.Slot == 0 && d.Actor != TownStaff.Publican) is { } relief)
        {
            duties.Remove(relief.Actor);
            brain.ReleaseDuty(relief.Actor);
            var n = neighbors[relief.Actor];
            if (n.VisitStage == "inside" && n.Node == venues[0].Door) ResumeDayOut(brain, n);
            servingGuest = -1;
            pourStarted = -1;
        }
        foreach (var place in venues)
        {
            var demand = Demand(place, hour);
            if (demand == 0) continue;
            // Leave the counter clear even if the owner is still on his way.
            var filled = place.Id == Club && TownStaff.Publican < population ? 1 : 0;
            foreach (var d in duties.Values)
                if (d.Site == place.Id && d.Actor < population) filled |= 1 << d.Slot;
            for (int slot = 0; slot < demand; slot++)
            {
                if ((filled & (1 << slot)) != 0) continue;
                var guest = ChooseVisitor(brain, place);
                if (guest is null) break;
                EndStay(brain, guest.Id);
                var d = Book(guest, place.Id, place.Id, place.Doorstep, Math.PI, slot)!;
                d.Visit = new(place, slot);
            }

            // A large manual jump represents missed travel. Reconstruct the
            // occupied seats, including people who were already en route.
            if (!skipped && firstNewResident >= population || !place.IsOpen(hour) ||
                place.Id != "studio" && hour >= place.Open && hour - place.Open < .25) continue;
            foreach (var d in duties.Values)
            {
                if (d.Visit is not { Leaving: false } v || v.Building != place || d.Actor >= population ||
                    d.Arrived >= 0 || d.Slot >= demand || !skipped && d.Actor < firstNewResident) continue;
                var n = neighbors[d.Actor];
                if (n.Crossing || n.VehicleId.HasValue) continue;
                ArriveDuringClockJump(n, place.Door);
                v.Leg = v.Route.Length;
                n.Position = v.Route[^1];
                n.Yaw = v.Station.Yaw;
                d.Arrived = elapsed;
            }
        }
    }

    private static string AtWork(string pose) => pose switch
    {
        "piano" => "Playing a boogie-woogie number at Ott’s Bar.",
        "bartender" => "Polishing the glasses and tending bar.",
        "barsetup" => "Polishing glassware and setting up Ott’s Bar.",
        "barclean" => "Wiping down the counter and closing up Ott’s Bar.",
        "tabletoast" or "dancetoast" => "Sharing a last round at Ott’s Bar.",
        "toast" => "Raising a glass with the regulars.",
        "supper" => "Sharing a late supper at Ott’s Bar.",
        "swingdance" => "Swing dancing to the piano.",
        "printing" => "Running the morning edition off the press.",
        "typing" => "Typing up a story for the Daily News.",
        _ => "Tying a stack of papers for delivery."
    };

    private bool DirectVisit(Appointment d, Neighbor n, double h)
    {
        var v = d.Visit!;
        var place = v.Building;
        var owner = n.Id == TownStaff.Publican && place.Id == Club;
        var ownerShift = TownStaff.Roster[TownStaff.Publican];
        var throughDoor = n.Node == place.Door && n.VisitStage == "inside";
        var arrived = throughDoor && v.Leg == v.Route.Length;
        var age = d.Arrived < 0 ? 0 : elapsed - d.Arrived;
        // Hold patrons through the last set on a running clock.
        // A held clock still lets customers finish and turn over their seats.
        var lastCall = dayCycle && h is >= 1 and < 2 && place.Id == Club;
        // Let successive pairs start down the aisle three seconds apart.
        // The two pairs of counter stools are separated by a supper table.
        // The schedule shortcut uses the same queue as a live closing.
        if (place.Id == Club && !owner && throughDoor && !v.Leaving && !place.IsOpen(h))
        {
            if (v.LeaveAt < 0) v.LeaveAt = elapsed + 3 * (d.Slot < 2 ? 5 : d.Slot / 2 - 1);
        }
        else v.LeaveAt = -1;
        if (elapsed >= v.LeaveAt && ((owner ? !ownerShift.Active(h, dayCycle) : d.Slot >= Demand(place, h)) ||
            !lastCall && v.Station.Task == "supper" && age >= 92 + d.Slot * 8 + n.Id % 37 ||
            v.Drinks == 3 && !lastCall && elapsed - v.FinishedAt >= 3 + n.Id % 4))
        {
            if (!throughDoor) return false;
            if (!v.Leaving)
            {
                v.Leaving = true;
                v.Leg = Math.Max(0, v.Leg - 1);
                if (place.Id == Club) lastNightOut[n.Id] = elapsed;
            }
        }
        if (v.Leaving && v.Leg < 0) return false;
        d.Inside = throughDoor || (owner ? ownerShift.Active(h, false) : place.IsOpen(h)) &&
            n.Node == place.Door && (n.VisitStage == "entering" ||
            n.VisitStage == "" && n.Position.Distance(place.Doorstep) < .3);
        d.Pose = arrived && !v.Leaving ? v.Station.Task : "";
        if (d.Pose is "supper" or "swingdance" && v.ServedAt >= 0)
            d.Pose = d.Pose == "supper" ? "tabletoast" : "dancetoast";
        if (owner && d.Pose == "bartender" && !place.IsOpen(h))
            d.Pose = h >= ownerShift.Start ? "barsetup" : "barclean";
        var title = place.Id == "studio" ? (arrived ? "Practicing swing steps at the dance studio." : "Heading to dance class.") :
            v.Leaving ? place.Id == Club ? "Leaving Ott’s Bar." : "Finishing the morning shift." : d.Pose.Length > 0 ? AtWork(d.Pose) :
            place.Id == Club ? "Heading to Ott’s Bar." : "Heading to the Daily News.";
        if (d.Pose == "toast") title = v.Drinks == 3 && lastCall ? "Listening to the last songs before closing." :
            v.Drinks == 3 ? "Feeling unsteady after three drinks. Time to walk home." :
            v.ServedAt >= 0 ? DrinkStories[v.Drinks] : WaitingStories[v.Drinks];
        if (d.Pose == "bartender" && servingGuest >= 0) title = pourStarted < 0
            ? "Moving along the bar to the next stool." : "Sliding a fresh glass across the counter.";
        if (elapsed < v.LeaveAt) title = "Waiting for the aisle to clear at closing time.";
        if (owner && ReceivingSupplies(n.Id) is string supplies) title = supplies;
        if (d.LastIntent is not { } last || last.Inside != d.Inside || last.Narrative != title)
        {
            var intent = d.LastIntent = new AgentIntent(d.Kind, title, d.Target.X, d.Target.Z, !d.Inside, d.Inside,
                false, null, null, d.Site, d.Pose, elapsed + 3600, [], 0);
            intelligence!.Assign(n.Id, intent);
        }
        return true;
    }

    private bool MoveInsideVenue(Neighbor n, double dt)
    {
        if (!duties.TryGetValue(n.Id, out var d) || d.Visit is not { } v ||
            n.VisitStage != "inside" || n.Node != v.Building.Door) return false;
        n.State = d.LastIntent!.Narrative;
        if (v.Leg == v.Route.Length)
        {
            n.Yaw = v.Station.Yaw;
            if (d.Arrived < 0) d.Arrived = elapsed;
            if (v.Station.Task == "bartender" && ReceivingSupplies(n.Id) != null) return true;
            if (d.Pose is "barsetup" or "barclean" || v.Station.Task == "bartender" && servingGuest >= 0)
            {
                var target = d.Pose == "bartender" ? neighbors[servingGuest].Position.X :
                    v.Route[^1].X + 1.66 * Math.Sin((elapsed - d.Arrived) * .47);
                var dx = target - n.Position.X;
                n.Walking = Math.Abs(dx) > .01;
                n.Position += new Point(Math.Clamp(dx, -1.6 * dt, 1.6 * dt), 0);
            }
            return true;
        }
        var next = v.Route[v.Leg];
        var delta = next - n.Position;
        if (delta.Length > .01)
        {
            n.Walking = true;
            n.Yaw = Math.Atan2(delta.X, delta.Z);
            n.Position += delta.Normalized * Math.Min(delta.Length, n.Pace * dt);
        }
        if (n.Position.Distance(next) < .01)
        {
            n.Position = next;
            v.Leg += v.Leaving ? -1 : 1;
        }
        return true;
    }

    private ActivityPose? VenuePose(Neighbor n, Appointment d, Visit v)
    {
        if (n.Node != v.Building.Door || n.VisitStage != "inside" ||
            !v.Building.IsOpen(ClockHour) && v.Building.Id != Club) return null;
        var progress = (elapsed + (v.Station.Task == "swingdance" ? 0 : n.Id * .84)) % 6 / 6;
        if (d.Pose is "toast" or "tabletoast" or "dancetoast") progress = v.ServedAt < 0 ? 0 : Math.Clamp((elapsed - v.ServedAt) / DrinkDuration, 0, 1);
        if (d.Pose == "bartender") progress = pourStarted < 0 ? 0 : Math.Clamp((elapsed - pourStarted) / ServiceDuration, 0, 1);
        return new($"{d.Site}/{d.Slot}", d.Pose.Length == 0 ? "aisle" : d.Pose,
            n.Position.X, n.Position.Z, n.Yaw, progress);
    }
}
