using IsometricTownSimulation.Activities;
using IsometricTownSimulation.Employment;
using IsometricTownSimulation.Events.Scheduled;
using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Housing;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Residents;
using static IsometricTownSimulation.TownSimulation;

namespace IsometricTownSimulation.Venues;

/// <summary>
/// Books and directs venue visits, including arrival, seating, closing time, and departure.
/// </summary>
internal sealed class VenueVisits(TownSimulation town, int seed)
{
    internal const string Club = Nightlife.Site;

    private readonly Venue[] venues = [Nightlife.CreateVenue(), FirstEdition.CreateVenue(), DanceClass.CreateVenue()];
    private readonly LastCall lastCall = new(town, seed);
    private readonly Nightlife nightlife = new(town);

    internal IReadOnlyList<Venue> Places => venues;
    internal Nightlife Nightlife => nightlife;
    internal LastCall LastCall => lastCall;
    internal bool ClosingSeek { get; set; }
    internal Venue Tavern => venues[0];
    internal bool ClosingCrowdAtDoor => lastCall.CrowdAtDoor;
    internal static bool ClosingWindow(double h) => LastCall.InWindow(h);

    /// <summary>
    /// Clears temporary nightlife and closing state and resolves each venue’s entrance on the walking network.
    /// </summary>
    internal void SetUpVenues()
    {
        nightlife.Reset();
        ClosingSeek = false;
        lastCall.Reset();
        town.NightWalks.Reset();
        foreach (var place in venues)
            place.Door = town.EntranceNode(place.Doorstep);
    }

    /// <summary>
    /// Ranks available adult visitors by distance and venue preferences, excluding conflicting duties,
    /// recent patrons, and residents in the middle of a crossing or vehicle trip.
    /// </summary>
    /// <param name="brain">Source of identities, personality traits, and attendance eligibility.</param>
    /// <param name="place">Venue seeking a participant.</param>
    /// <param name="staging">Whether to require a guest who can be placed immediately without interrupting travel.</param>
    /// <returns>The best eligible resident, or <see langword="null"/> if none qualify.</returns>
    private Resident? ChooseVisitor(IntelligenceWorld brain, Venue place, bool staging = false)
    {
        // Keep children, on-duty responders and occupied cars out of the selection.
        // Prefer a nearby adult, a sociable patron, or an early riser on the press.
        Resident? best = null;
        var score = double.MaxValue;
        for (int id = 0; id < town.Population; id++)
        {
            var n = town.Residents[id];
            var home = town.Homes.Households[id];
            var r = brain.Residents[id];
            if (r.Appearance!.Category == "child" || r.Role is "postal" or "officer" or "mechanic" || TownStaff.Roster.ContainsKey(id) ||
                town.Schedule.HasDuty(id) || town.Scheduled.IsDining(id) || n.Crossing || town.Events.IsInspecting(id) ||
                n.VehicleId.HasValue || n.VisitStage is "entering" or "exiting" or "retreating" ||
                home.Hangover || staging && (n.Walking || n.Path.Count != 0 || n.WaitingCrossing >= 0 ||
                    n.CourtesyPoint.HasValue || home.Commute?.Intent != null || town.Recovery.IsRecoveryDuty(id) ||
                    town.Police.IsPoliceDuty(id) || town.Events.Incidents.Collision?.Person == n || town.Courtesy.OnRoad(n.Position)) ||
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

    /// <summary>
    /// Ends interrupted walks and releases bookings that no longer fit the selected time,
    /// retaining bar guests needed for a requested closing scene.
    /// </summary>
    /// <param name="brain">Decision model used to release duties and resume daytime activity.</param>
    /// <param name="hour">New time of day in decimal town hours.</param>
    /// <param name="stageClosing">Whether to keep the closing crowd available for a staged departure.</param>
    internal void CloseMissedVisits(IntelligenceWorld brain, double hour, bool stageClosing)
    {
        // Scrubbing time never completes a round or spends part of a walk.
        // Release the transient appointment so the new clock can place its guest.
        nightlife.ResetCounter();
        lastCall.Reset();
        town.Program.Remove(BarClosing);
        foreach (var d in town.Schedule.Duties.Values.Where(d => d.WalkHome != null).ToArray())
        {
            town.Schedule.RemoveDuty(d.Actor);
            if (ReferenceEquals(d.LastIntent, brain.GetCurrentIntent(d.Actor)))
                brain.ReleaseDuty(d.Actor, d, DecisionOutcome.Interrupted, "A clock change cut short the walk home.");
        }
        foreach (var d in town.Schedule.Duties.Values.Where(d => d.Visit != null).ToArray())
        {
            var v = d.Visit!;
            if (v.Building.IsOpen(hour) && d.Slot < v.Building.StaffAndGuests(hour)) continue;
            var n = town.Residents[d.Actor];
            if (stageClosing && v.Building.Id == Club && (lastCall.IsGuest(d) || v.Leaving))
            {
                v.StagedClosing = true;
                continue;
            }
            town.Schedule.RemoveDuty(n.Id);
            brain.ReleaseDuty(n.Id, d, DecisionOutcome.Interrupted, "A clock change cut short the venue visit.");
            if (n.Id < town.Population && n.Node == v.Building.Door && n.VisitStage == "inside")
                town.Homes.ResumeDayOut(brain, n);
        }
    }

    /// <summary>Finds an eligible guest, ends any home stay, and books a visit at the requested station.</summary>
    /// <param name="place">Venue with an available station.</param>
    /// <param name="slot">Zero-based station index in the venue.</param>
    /// <param name="staging">Whether to seat the guest immediately for a reconstructed scene.</param>
    /// <returns>True if a guest was assigned, false when no eligible visitor was available.</returns>
    internal bool TryBookVisitor(Venue place, int slot, bool staging = false)
    {
        if (ChooseVisitor(town.Brain, place, staging) is not { } guest) return false;
        town.Homes.EndStay(town.Brain, guest.Id);
        var duty = town.Schedule.Book(guest, place.Id, place.Id, place.Doorstep, DecisionType.AssignedActivity,
            new("Venue booking", "The venue had an open place for this visit.", place.Open, place.Close,
                Eligibility: "Available adult with a reserved place"), Math.PI, slot)!;
        var visit = duty.Visit = new(place, slot);
        if (staging) SeatVisitor(duty, guest, visit);
        return true;
    }

    /// <summary>Reconstructs a completed arrival by placing the guest at the end of the indoor route.</summary>
    /// <param name="duty">Appointment whose arrival timestamp is set.</param>
    /// <param name="guest">Participant to position and orient at the station.</param>
    /// <param name="visit">Visit whose route is marked complete.</param>
    private void SeatVisitor(Appointment duty, Resident guest, Visit visit)
    {
        town.Homes.ArriveDuringClockJump(guest, visit.Building.Door);
        visit.Leg = visit.Route.Length;
        guest.Position = visit.Route[^1];
        guest.Yaw = visit.Station.Yaw;
        duty.Arrived = town.Elapsed;
    }

    /// <summary>
    /// Fills available venue stations, reserves the bar owner’s place, and reconstructs arrivals
    /// when the time or active population changes.
    /// </summary>
    /// <param name="hour">Current time of day in decimal town hours.</param>
    /// <param name="skipped">Whether an explicit time change skipped normal travel.</param>
    /// <param name="firstNewResident">First newly active resident ID, or the population count if nobody joined.</param>
    /// <param name="stageClosing">Whether to arrange the special last-call departure sequence.</param>
    internal void Plan(double hour, bool skipped, int firstNewResident, bool stageClosing)
    {
        lastCall.Plan(hour, skipped, stageClosing);
        nightlife.RestoreBartender(firstNewResident);
        foreach (var place in venues)
        {
            var demand = place.StaffAndGuests(hour, town.DayCycle);
            if (demand == 0) continue;
            // Leave the counter clear even if the owner is still on his way.
            var filled = place.Id == Club && TownStaff.Publican < town.Population ? 1 : 0;
            foreach (var d in town.Schedule.Duties.Values)
                if (d.Site == place.Id && d.Actor < town.Population) filled |= 1 << d.Slot;
            for (int slot = 0; slot < demand; slot++)
            {
                if ((filled & (1 << slot)) != 0) continue;
                if (!TryBookVisitor(place, slot)) break;
            }

            // A large manual jump represents missed travel. Reconstruct the
            // occupied seats, including people who were already en route.
            if (!skipped && firstNewResident >= town.Population || !place.IsOpen(hour) ||
                place.Id != "studio" && hour >= place.Open && hour - place.Open < .25) continue;
            foreach (var d in town.Schedule.Duties.Values)
            {
                if (d.Visit is not { Leaving: false } v || v.Building != place || d.Actor >= town.Population ||
                    d.Arrived >= 0 || d.Slot >= demand || !skipped && d.Actor < firstNewResident) continue;
                var n = town.Residents[d.Actor];
                if (n.Crossing || n.VehicleId.HasValue) continue;
                SeatVisitor(d, n, v);
            }
        }
    }

    /// <summary>
    /// Updates the visit’s intent and pose and starts the reverse aisle walk when the shift,
    /// seat allocation, or guest’s stay ends.
    /// </summary>
    /// <param name="d">Appointment linked to the visit.</param>
    /// <param name="n">Staff member or guest assigned to the station.</param>
    /// <param name="h">Current time of day in decimal town hours.</param>
    /// <returns>True while the appointment still controls the visit, including its walk back to the door.</returns>
    internal bool DirectVisit(Appointment d, Resident n, double h)
    {
        var v = d.Visit!;
        var place = v.Building;
        var owner = n.Id == TownStaff.Publican && place.Id == Club;
        var ownerShift = TownStaff.Roster[TownStaff.Publican];
        var throughDoor = n.Node == place.Door && n.VisitStage == "inside";
        var arrived = throughDoor && v.Leg == v.Route.Length;
        var age = d.Arrived < 0 ? 0 : town.Elapsed - d.Arrived;
        var finalSet = place.Id == Club && LastCall.FinalSet(h, town.DayCycle);
        lastCall.QueueDeparture(v, d.Slot, place.Id == Club && !owner && throughDoor && !v.Leaving && !place.IsOpen(h));
        if (town.Elapsed >= v.LeaveAt && ((owner ? !ownerShift.Active(h, town.DayCycle) : d.Slot >= place.StaffAndGuests(h, town.DayCycle)) ||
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
        if (town.Elapsed < v.LeaveAt) title = "Waiting for the aisle to clear at closing time.";
        if (owner && town.Scheduled.Deliveries.ReceivingSupplies(n.Id) is string supplies) title = supplies;
        if (d.LastIntent is not { } last || last.Inside != d.Inside || last.Narrative != title)
        {
            var intent = d.LastIntent = new AgentIntent(d.Kind, title, d.Target.X, d.Target.Z, !d.Inside, d.Inside,
                false, null, null, d.Site, d.Pose, town.Elapsed + 3600, [], 0);
            d.Assign(town.Brain, intent);
        }
        return true;
    }

    /// <summary>
    /// Moves a participant along the indoor route in either direction and handles the bartender’s
    /// movements along the counter once at the station.
    /// </summary>
    /// <param name="n">Resident whose current indoor visit supplies the route.</param>
    /// <param name="dt">Time available for movement in simulation seconds.</param>
    /// <returns>True when the venue handled this step, including time spent at the station.</returns>
    internal bool MoveInsideVenue(Resident n, double dt)
    {
        if (!town.Schedule.Duties.TryGetValue(n.Id, out var d) || d.Visit is not { } v ||
            n.VisitStage != "inside" || n.Node != v.Building.Door) return false;
        n.State = d.LastIntent!.Narrative;
        if (v.Leg == v.Route.Length)
        {
            n.Yaw = v.Station.Yaw;
            if (d.Arrived < 0) d.Arrived = town.Elapsed;
            if (v.Station.Task == "bartender" && town.Scheduled.Deliveries.ReceivingSupplies(n.Id) != null) return true;
            if (d.Pose is "barsetup" or "barclean" || v.Station.Task == "bartender" && nightlife.ServingGuest >= 0)
            {
                var target = d.Pose == "bartender" ? town.Residents[nightlife.ServingGuest].Position.X :
                    v.Route[^1].X + 1.66 * Math.Sin((town.Elapsed - d.Arrived) * .47);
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

    /// <summary>
    /// Selects the indoor gesture and animation timing for a visitor, synchronizing toasts and pours.
    /// </summary>
    /// <param name="n">Resident whose world position and heading anchor the animation.</param>
    /// <param name="d">Appointment supplying the station identifier and pose.</param>
    /// <param name="v">Visit with the venue, station task, and serving state.</param>
    /// <returns>The indoor pose, or <see langword="null"/> when the visit is outside its visible area or hours.</returns>
    internal ActivityPose? VenuePose(Resident n, Appointment d, Visit v)
    {
        if (n.Node != v.Building.Door || n.VisitStage != "inside" ||
            !v.Building.IsOpen(town.ClockHour) && v.Building.Id != Club) return null;
        var progress = (town.Elapsed + (v.Station.Task == "swingdance" ? 0 : n.Id * .84)) % 6 / 6;
        if (d.Pose is "toast" or "tabletoast" or "dancetoast") progress = nightlife.DrinkProgress(v);
        if (d.Pose == "bartender") progress = nightlife.PourProgress;
        return new($"{d.Site}/{d.Slot}", d.Pose.Length == 0 ? "aisle" : d.Pose,
            n.Position.X, n.Position.Z, n.Yaw, progress);
    }
}
