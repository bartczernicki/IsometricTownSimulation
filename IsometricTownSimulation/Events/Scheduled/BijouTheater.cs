using IsometricTownSimulation.Activities;
using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Residents;
using IsometricTownSimulation.Transportation.Roads;

namespace IsometricTownSimulation.Events.Scheduled;

/// <summary>
/// Organizes admission to the evening feature at the Bijou Theater.
/// The usher takes one ticket at a time from 7 to 8 PM. Each guest moves
/// up the line, enters the theater and stays for the film.
/// </summary>
internal sealed class BijouTheater(TownSimulation town)
{
    // Admission runs under the canopy on the north side of the Bijou.
    // Only the current ticket holder shares the usher's animation clock.
    private static readonly Point TicketStand = new(-33.85, 38.19), TheatreDoor = new(-33, 37.85);
    private static Point TicketPosition(int index) => new(-32.81 + .9 * index, TicketStand.Z);
    private const double TicketDuration = 3.5;
    private readonly List<Appointment> ticketLine = [];
    private Appointment? usher;
    private double ticketStart = -1;

    internal static Point BoxOffice => (TicketStand + TicketPosition(0)) * .5;

    /// <summary>Checks whether the usher can be featured at the first ticket handoff or between guests.</summary>
    /// <param name="alreadyAnnounced">Whether this occurrence already has a bulletin entry.</param>
    /// <returns>The usher to feature, or <see langword="null"/> if the line is inactive or still forming.</returns>
    internal Appointment? ActiveUsher(bool alreadyAnnounced) =>
        usher?.Pose is "usher" or "doorman" && ticketLine.Count > 0 &&
        (alreadyAnnounced || ticketLine[0].Pose == "ticket") ? usher : null;

    internal void ClearLine()
    {
        ticketStart = -1;
        ticketLine.Clear();
        usher = null;
    }

    /// <summary>
    /// Books an usher and up to six guests within the theater's remaining capacity.
    /// Keeps the window available until at least one guest can join the usher.
    /// </summary>
    /// <param name="brain">The controller that supplies theater occupancy, capacity and workplace details.</param>
    /// <param name="h">The current town time in fractional hours on the 24-hour clock.</param>
    /// <param name="skipped">Whether a clock jump may have skipped part of the journey.</param>
    internal void Plan(IntelligenceWorld brain, double h, bool skipped)
    {
        var booking = h >= 19 - town.Schedule.TravelLead(40) && h < 20;
        if (!booking) { town.Program.CloseWindow("bijou"); return; }
        if (town.Program.HasWindow("bijou"))
        {
            // A clock jump can overtake an earlier booking's walk to the box office.
            if (skipped && h >= 19 && town.Program.Find("bijou") == null) PlaceTicketLine();
            return;
        }
        ClearLine();
        var available = Math.Min(6, brain.Site("theater").Capacity - brain.Site("theater").Occupancy);
        if (available <= 0) return;
        var staff = town.Schedule.NearbyResident(TicketStand, workplace: brain.Site("theater").PlaceId);
        if (staff is null || staff.Position.Distance(TicketStand) > 26 || town.WalkDetours.CrossesRoad(staff.Position, TicketStand))
            staff = town.Schedule.NearbyResident(TicketStand, preferSameSide: true);
        usher = town.Schedule.Book(staff, "usher", "theater", TicketStand, DecisionType.AssignedActivity,
            new("Picture show", "Check tickets at the Bijou.", 19, 20, Eligibility: "Available adult, preferably theater staff"), Math.PI / 2);
        if (usher is null) return;
        for (var i = 0; i < available; i++)
        {
            var mark = TicketPosition(i);
            var guest = town.Schedule.NearbyResident(mark, preferSameSide: true);
            if (guest == null) break;
            ticketLine.Add(town.Schedule.Book(guest, "moviegoer", "theater", mark, DecisionType.AssignedActivity,
                new("Picture show", "Attend the evening show at the Bijou.", 19, 20,
                    Eligibility: "Nearby adult with a place at the theater"), -Math.PI / 2, i)!);
        }
        // Only consume the show once an usher and at least one guest can attend.
        // Empty towns can try again when the population is restored.
        if (ticketLine.Count == 0) return;
        town.Program.OpenWindow("bijou");
        if (h >= 19 && (skipped || town.Paused)) PlaceTicketLine();
    }

    /// <summary>
    /// Places the usher and up to three waiting guests at their marks when the clock skips the approach.
    /// </summary>
    private void PlaceTicketLine()
    {
        if (usher is null || !town.Schedule.StillExpected(usher) || ticketLine.Count == 0) return;
        if (!town.Schedule.AtMark(usher)) town.Schedule.SkipWalkTo(usher);
        for (var i = 0; i < Math.Min(3, ticketLine.Count); i++)
            if (town.Schedule.StillExpected(ticketLine[i]) && !town.Schedule.AtMark(ticketLine[i])) town.Schedule.SkipWalkTo(ticketLine[i]);
    }

    /// <summary>
    /// Removes unavailable guests, moves arrivals ahead of distant walkers and times
    /// each ticket exchange before directing its holder through the theater door.
    /// </summary>
    /// <param name="h">The current town time in fractional hours on the 24-hour clock.</param>
    internal void AdvanceAdmissions(double h)
    {
        if (usher == null) return;
        if (h < 19 - town.Schedule.TravelLead(40) || h >= 20 || !town.Schedule.StillExpected(usher) || town.Elapsed - usher.Started > 145)
        {
            ClearLine();
            return;
        }
        for (var i = ticketLine.Count - 1; i >= 0; i--)
        {
            if (town.Schedule.StillExpected(ticketLine[i])) continue;
            if (i == 0) ticketStart = -1;
            ticketLine.RemoveAt(i);
        }
        if (ticketLine.Count == 0) { ClearLine(); return; }
        // Order by actual arrival if a person is still on the other side
        // of the road. Someone in the queue should never wait for a walker
        // who hasn't reached the theatre yet.
        for (var i = 1; i < ticketLine.Count; i++)
        {
            var current = ticketLine[i];
            if (!town.Schedule.AtMark(current)) continue;
            var front = i;
            while (front > 0 && town.Resident(ticketLine[front - 1].Actor).Position.Distance(TicketStand) > 6.5)
                front--;
            if (front == i) continue;
            ticketLine.RemoveAt(i);
            ticketLine.Insert(front, current);
        }
        for (var i = 0; i < ticketLine.Count; i++) ticketLine[i].Target = TicketPosition(i);
        var holder = ticketLine[0];
        if (h < 19 || !town.Schedule.AtMark(usher) || !town.Schedule.AtMark(holder)) { ticketStart = -1; return; }
        if (ticketStart < 0) ticketStart = town.Elapsed;
        if (town.Elapsed - ticketStart < TicketDuration) return;
        ticketStart = -1;
        holder.Inside = true;
        holder.Target = TheatreDoor;
        holder.Arrived = town.Elapsed;
        var n = town.Resident(holder.Actor);
        n.Node = town.EntranceNode(TheatreDoor);
        ticketLine.RemoveAt(0);
    }

    /// <summary>
    /// Updates a guest's or usher's pose and synchronizes both sides of the ticket exchange.
    /// </summary>
    /// <param name="d">The usher or moviegoer appointment, including admission and seat timing.</param>
    /// <param name="h">The current town time in fractional hours on the 24-hour clock.</param>
    /// <param name="at">Whether the resident has reached the current target.</param>
    /// <returns>The activity description, or <see langword="null"/> when the appointment should end.</returns>
    internal string? PictureShowStory(Appointment d, double h, bool at)
    {
        if (d.Inside)
        {
            if (h < 19 || h >= 21.4 + .07 * d.Slot || town.Elapsed - d.Arrived >= 84) return null;
            return town.Resident(d.Actor).VisitStage == "inside"
                ? "Watching the Saturday feature at the Bijou." : "Finding a seat in the balcony.";
        }
        if (usher == null || d != usher && !ticketLine.Contains(d)) return null;
        if (!at) return d == usher ? "Opening the doors for the evening feature." : "Joining the line at the Bijou.";
        if (ticketStart >= 0 && (d == usher || d == ticketLine[0]))
        {
            d.Progress = Math.Clamp((town.Elapsed - ticketStart) / TicketDuration, 0, 1);
            d.Pose = d == usher ? "usher" : "ticket";
            return d == usher ? "Tearing balcony tickets at the Bijou." : "Handing a ticket to the usher.";
        }
        d.Pose = d == usher ? "doorman" : "queue";
        d.Progress = (town.Elapsed + d.Actor) % 6 / 6;
        return d == usher ? "Welcoming the Saturday crowd." : "Waiting under the marquee, ticket in hand.";
    }

    /// <summary>
    /// Moves a guest directly to the next place in line on clear pavement, avoiding a trip back to the corner.
    /// </summary>
    /// <param name="n">The guest taking a step.</param>
    /// <param name="target">The new place in line.</param>
    /// <param name="dt">The duration of this step in simulation seconds.</param>
    /// <returns><see langword="true"/> if the queue handled movement, or <see langword="false"/> to use ordinary routing.</returns>
    internal bool StepInLine(Resident n, Point target, double dt)
    {
        if (n.VisitStage != "" || n.Crossing || Math.Abs(n.Position.Z - TicketStand.Z) > .08 ||
            n.Position.X < TicketStand.X - .1 || n.Position.X > TicketPosition(5).X + .1 ||
            n.Position.Distance(target) > 5.5 || !WalkDetours.WalkingBodyClear(n.Position, target, town.Society.NearbyCars(n.Position, 10)))
            return false;
        var delta = target - n.Position;
        n.Path = ArraySegment<int>.Empty;
        n.Detour.Clear();
        n.GoalNode = -1;
        n.Walking = true;
        n.Yaw = Math.Atan2(delta.X, delta.Z);
        n.Position += delta.Normalized * Math.Min(delta.Length, dt * n.Pace);
        n.State = "Moving up in line";
        return true;
    }
}
