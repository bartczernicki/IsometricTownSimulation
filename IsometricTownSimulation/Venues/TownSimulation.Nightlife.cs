using IsometricTownSimulation.Activities;
using IsometricTownSimulation.Employment;
using IsometricTownSimulation.Events.Scheduled;
using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Housing;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Residents;
using IsometricTownSimulation.Venues;

namespace IsometricTownSimulation;

public sealed partial class TownSimulation
{
    internal const string BarClosing = "barclose";
    internal const int BarCloseHour = LastCall.CloseHour;
    private const string Club = Nightlife.Site;

    private readonly Venue[] venues = [Nightlife.CreateVenue(), FirstEdition.CreateVenue(), DanceClass.CreateVenue()];
    private readonly Nightlife nightlife;
    private readonly LastCall lastCall;
    private bool closingSeek;

    internal Venue Tavern => venues[0];
    internal bool ClosingCrowdAtDoor => lastCall.CrowdAtDoor;
    private static bool ClosingWindow(double h) => LastCall.InWindow(h);

    private void SetUpVenues()
    {
        nightlife.Reset();
        closingSeek = false;
        lastCall.Reset();
        nightDepartures = nextMark = 0;
        curbMarks.Clear();
        foreach (var place in venues)
            place.Door = EntranceNode(place.Doorstep);
    }

    private Resident? ChooseVisitor(IntelligenceWorld brain, Venue place, bool staging = false)
    {
        // Keep children, on-duty responders and occupied cars out of the selection.
        // Prefer a nearby adult, a sociable patron, or an early riser on the press.
        Resident? best = null;
        var score = double.MaxValue;
        for (int id = 0; id < population; id++)
        {
            var n = neighbors[id];
            var home = homes[id];
            var r = brain.Residents[id];
            if (r.Appearance!.Category == "child" || r.Role is "postal" or "officer" or "mechanic" || TownStaff.Roster.ContainsKey(id) ||
                duties.ContainsKey(id) || IsDining(id) || n.Crossing || IsInspecting(id) ||
                n.VehicleId.HasValue || n.VisitStage is "entering" or "exiting" or "retreating" ||
                home.Hangover || staging && (n.Walking || n.Path.Count != 0 || n.WaitingCrossing >= 0 ||
                    n.CourtesyPoint.HasValue || home.Commute?.Intent != null || IsRecoveryDuty(id) ||
                    IsPoliceDuty(id) || incidents.Collision?.Person == n || OnRoad(n.Position)) ||
                home.Phase == HomePhase.Away && !brain.CanAttend(id) ||
                nightlife.RecentlyVisited(id)) continue;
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
        nightlife.ResetCounter();
        lastCall.Reset();
        Program.Remove(BarClosing);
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
            if (stageClosing && v.Building.Id == Club && (lastCall.IsGuest(d) || v.Leaving))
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

    internal bool TryBookVisitor(Venue place, int slot, bool staging = false)
    {
        if (ChooseVisitor(Brain, place, staging) is not { } guest) return false;
        EndStay(Brain, guest.Id);
        var duty = Book(guest, place.Id, place.Id, place.Doorstep, Math.PI, slot)!;
        var visit = duty.Visit = new(place, slot);
        if (staging) SeatVisitor(duty, guest, visit);
        return true;
    }

    private void SeatVisitor(Appointment duty, Resident guest, Visit visit)
    {
        ArriveDuringClockJump(guest, visit.Building.Door);
        visit.Leg = visit.Route.Length;
        guest.Position = visit.Route[^1];
        guest.Yaw = visit.Station.Yaw;
        duty.Arrived = elapsed;
    }

    private void PlanVenueVisits(double hour, bool skipped, int firstNewResident, bool stageClosing)
    {
        lastCall.Plan(hour, skipped, stageClosing);
        nightlife.RestoreBartender(firstNewResident);
        foreach (var place in venues)
        {
            var demand = place.StaffAndGuests(hour, dayCycle);
            if (demand == 0) continue;
            // Leave the counter clear even if the owner is still on his way.
            var filled = place.Id == Club && TownStaff.Publican < population ? 1 : 0;
            foreach (var d in duties.Values)
                if (d.Site == place.Id && d.Actor < population) filled |= 1 << d.Slot;
            for (int slot = 0; slot < demand; slot++)
            {
                if ((filled & (1 << slot)) != 0) continue;
                if (!TryBookVisitor(place, slot)) break;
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
                SeatVisitor(d, n, v);
            }
        }
    }

    private bool DirectVisit(Appointment d, Resident n, double h)
    {
        var v = d.Visit!;
        var place = v.Building;
        var owner = n.Id == TownStaff.Publican && place.Id == Club;
        var ownerShift = TownStaff.Roster[TownStaff.Publican];
        var throughDoor = n.Node == place.Door && n.VisitStage == "inside";
        var arrived = throughDoor && v.Leg == v.Route.Length;
        var age = d.Arrived < 0 ? 0 : elapsed - d.Arrived;
        var finalSet = place.Id == Club && LastCall.FinalSet(h, dayCycle);
        lastCall.QueueDeparture(v, d.Slot, place.Id == Club && !owner && throughDoor && !v.Leaving && !place.IsOpen(h));
        if (elapsed >= v.LeaveAt && ((owner ? !ownerShift.Active(h, dayCycle) : d.Slot >= place.StaffAndGuests(h, dayCycle)) ||
            nightlife.FinishedVisit(v, d.Slot, n.Id, age, finalSet)))
        {
            if (!throughDoor) return false;
            if (!v.Leaving)
            {
                v.Leaving = true;
                v.Leg = Math.Max(0, v.Leg - 1);
                if (place.Id == Club) nightlife.RecordDeparture(n.Id);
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
        var title = place.Id switch
        {
            "studio" => DanceClass.Story(arrived),
            Club => nightlife.Story(d, v, finalSet),
            _ => FirstEdition.Story(d, v)
        };
        if (elapsed < v.LeaveAt) title = "Waiting for the aisle to clear at closing time.";
        if (owner && deliveries.ReceivingSupplies(n.Id) is string supplies) title = supplies;
        if (d.LastIntent is not { } last || last.Inside != d.Inside || last.Narrative != title)
        {
            var intent = d.LastIntent = new AgentIntent(d.Kind, title, d.Target.X, d.Target.Z, !d.Inside, d.Inside,
                false, null, null, d.Site, d.Pose, elapsed + 3600, [], 0);
            intelligence!.Assign(n.Id, intent);
        }
        return true;
    }

    private bool MoveInsideVenue(Resident n, double dt)
    {
        if (!duties.TryGetValue(n.Id, out var d) || d.Visit is not { } v ||
            n.VisitStage != "inside" || n.Node != v.Building.Door) return false;
        n.State = d.LastIntent!.Narrative;
        if (v.Leg == v.Route.Length)
        {
            n.Yaw = v.Station.Yaw;
            if (d.Arrived < 0) d.Arrived = elapsed;
            if (v.Station.Task == "bartender" && deliveries.ReceivingSupplies(n.Id) != null) return true;
            if (d.Pose is "barsetup" or "barclean" || v.Station.Task == "bartender" && nightlife.ServingGuest >= 0)
            {
                var target = d.Pose == "bartender" ? neighbors[nightlife.ServingGuest].Position.X :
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

    private ActivityPose? VenuePose(Resident n, Appointment d, Visit v)
    {
        if (n.Node != v.Building.Door || n.VisitStage != "inside" ||
            !v.Building.IsOpen(ClockHour) && v.Building.Id != Club) return null;
        var progress = (elapsed + (v.Station.Task == "swingdance" ? 0 : n.Id * .84)) % 6 / 6;
        if (d.Pose is "toast" or "tabletoast" or "dancetoast") progress = nightlife.DrinkProgress(v);
        if (d.Pose == "bartender") progress = nightlife.PourProgress;
        return new($"{d.Site}/{d.Slot}", d.Pose.Length == 0 ? "aisle" : d.Pose,
            n.Position.X, n.Position.Z, n.Yaw, progress);
    }
}
