using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Intelligence.Perception;
using IsometricTownSimulation.Transportation;

namespace IsometricTownSimulation.Intelligence;

public sealed partial class IntelligenceWorld
{
    internal TravelTimeEstimator? Travel { get; init; }
    internal Func<int, double, (string Name, double InSeconds)?>? NextObligation { get; init; }
    internal bool ClockAdvances => Travel?.ClockAdvances == true;

    /// <summary>
    /// Estimates the remaining journey in simulation seconds, falling back to
    /// straight-line walking time when no route estimator is available.
    /// </summary>
    /// <param name="m">Resident whose current travel intent supplies the destination and travel mode.</param>
    /// <returns>The estimated time, or <see langword="null"/> when no journey can be estimated.</returns>
    private double? RemainingTravel(Mind m)
    {
        if (!m.Intent.Travelling || m.Partner != null || m.Stage == "Perform" && !m.OnDuty) return null;
        if (Travel != null) return Travel.Remaining(m.Identity.Id, m.Intent);
        return ObservationOf(m.Identity.Id) is { } o
            ? Distance(o.X, o.Z, m.Intent.DestinationX, m.Intent.DestinationZ) / .85 : null;
    }

    /// <summary>
    /// Records movement, a change of stage, or a recognized wait such as a traffic
    /// stop. Only simulation updates may refresh progress so inspecting a resident
    /// cannot extend their commitment.
    /// </summary>
    /// <param name="m">Resident whose last known progress is updated.</param>
    /// <param name="o">Current position to compare with the last recorded location.</param>
    private void ObserveProgress(Mind m, AgentSample o)
    {
        if (m.Goal == null) return;
        if (m.LastProgress < m.GoalStarted || m.LastLeg != m.Stage ||
            Distance(o.X, o.Z, m.LastX, m.LastZ) >= .5 ||
            Travel?.Waiting(m.Identity.Id) == true)
        {
            m.LastX = o.X;
            m.LastZ = o.Z;
            m.LastProgress = now;
            m.LastLeg = m.Stage;
        }
    }

    /// <summary>
    /// Gives an active resident 20 simulation seconds from the start of the goal
    /// or the most recent sign of progress before treating the journey as stalled.
    /// </summary>
    /// <param name="m">Resident with the journey under review.</param>
    /// <param name="o">Latest physical sample used to verify that the resident is active.</param>
    /// <returns>True while an active resident is within the progress window.</returns>
    private bool MakingProgress(Mind m, AgentSample o) =>
        o.Active && now - Math.Max(m.GoalStarted, m.LastProgress) < 20;

    private bool Feasible(Mind m, SemanticAffordance a, double distance) => Feasible(m, a, distance, hour);

    /// <summary>
    /// Estimates how much of the resident's day the journey consumes. Holding
    /// the clock removes this time cost while preserving distance costs and
    /// the elapsed-time limit on the goal.
    /// </summary>
    /// <param name="m">Resident whose travel options determine the estimate.</param>
    /// <param name="distance">Straight-line distance to the destination in world units.</param>
    /// <returns>Estimated travel cost in simulation seconds, or zero while the clock is held.</returns>
    private double CalendarTravel(Mind m, double distance) =>
        ClockAdvances ? Travel!.Estimate(m.Identity.Id, distance, m.Identity.VehicleId) : 0;

    /// <summary>
    /// Applies the same fallen-cargo response rules to live decisions and forecasts.
    /// Residents carrying tools get the first four simulation seconds to respond.
    /// Only an equipped backup can join a volunteer who is still collecting tools.
    /// </summary>
    /// <remarks>
    /// Callers check whether the hardware store is open. This check accounts for
    /// travel to the store, pickup before closing, and time to finish the repair
    /// before the call expires.
    /// </remarks>
    /// <param name="site">Candidate destination, potentially linked to a fallen cargo incident.</param>
    /// <param name="origin">Resident ID and starting position for the possible detour.</param>
    /// <param name="elapsed">Current or projected elapsed simulation time in seconds.</param>
    /// <param name="atHour">Current or projected town time in fractional hours.</param>
    /// <param name="hasTools">Whether the resident can help without collecting tools.</param>
    /// <returns>True when cargo response restrictions allow the trip or do not apply.</returns>
    private bool CanJoinResponse(SemanticAffordance site, in AgentSample origin, double elapsed, double atHour, bool hasTools)
    {
        if (site.EventId is not { } id || FindIncident(id) is not { IsFallenCargo: true } call) return true;

        // Existing goals survive a reload before residents reclaim their slots.
        var responders = 0;
        foreach (var other in minds)
        {
            if (other.Goal != site) continue;
            responders++;
            if (!hasTools || other.HasTools || responders >= site.Capacity) return false;
        }
        if (hasTools) return true;
        if (elapsed - call.Started < 4) return false;

        // Shop closing follows the town clock. Incident expiry uses elapsed time even
        // when the player holds the hour, so both travel legs still cost time.
        var shop = byAffordance["hardware"];
        var resident = residents[origin.Id];
        double Trip(double distance) => Travel?.Estimate(resident.Id, distance, resident.VehicleId) ?? distance / .85;
        var pickup = Trip(Distance(origin.X, origin.Z, shop.X, shop.Z)) + 4;
        if (ClockAdvances && pickup > (shop.Closes - atHour + 24) % 24 / TownSimulation.TownHoursPerSecond) return false;
        var finish = pickup + Trip(Distance(shop.X, shop.Z, site.X, site.Z)) + site.Duration;
        return finish + TravelTimeEstimator.ArrivalBuffer <= call.Expires - elapsed;
    }

    /// <summary>
    /// Checks whether travel and the activity fit within the goal's time limit.
    /// When the town clock advances, also checks closing time and, for optional
    /// visits, allows time to reach the next obligation.
    /// </summary>
    /// <param name="m">Resident whose transport options, patience and obligations affect the estimate.</param>
    /// <param name="a">Candidate site supplying the activity duration and opening hours.</param>
    /// <param name="distance">Straight-line distance to the destination in world units.</param>
    /// <param name="atHour">Current or projected town time in fractional hours.</param>
    /// <returns>True if no applicable travel, closing or scheduling constraint rules out the visit.</returns>
    private bool Feasible(Mind m, SemanticAffordance a, double distance, double atHour) =>
        TravelBudget(m, a, distance, atHour).Fits;

    private readonly record struct TripBudget(double? Mean, double? Limit, TravelLimit Constraint)
    {
        public bool Fits => Mean is null || Mean <= Limit;
    }

    // Reserve visit duration and onward travel first. Both gates use this same outbound budget.
    private TripBudget TravelBudget(Mind m, SemanticAffordance a, double distance, double atHour)
    {
        if (Travel is null || a.Activity == "assist") return default;
        var r = m.Identity;
        var travel = Travel.Estimate(r.Id, distance, r.VehicleId);
        var duration = ActivityDuration.Estimate(a.Duration, r.Personality.Patience);
        var limit = GoalTimeLimit - TravelTimeEstimator.ArrivalBuffer - duration;
        var constraint = TravelLimit.Goal;
        if (!ClockAdvances || travel > limit) return new(travel, limit, constraint);
        if (a.Opens != 0 || a.Closes != 24)
        {
            var remaining = (a.Closes - atHour + 24) % 24 / TownSimulation.TownHoursPerSecond - duration;
            if (remaining < limit) (limit, constraint) = (remaining, TravelLimit.Closing);
        }
        if (travel <= limit && a.Activity is not ("work" or "deliver") &&
            !(a.ResidentId == r.Id && a.Activity == "rest") && NextObligation?.Invoke(r.Id, atHour) is { } due)
        {
            var target = due.Name == "Return home" ? r.Home : r.Workplace;
            var onward = Distance(a.X, a.Z, target.X, target.Z);
            var reserve = due.Name == "Return home" ? onward / 1.5 : Travel.Estimate(r.Id, onward, r.VehicleId);
            var remaining = due.InSeconds - reserve - TravelTimeEstimator.ArrivalBuffer - duration;
            if (remaining < limit) (limit, constraint) = (remaining, TravelLimit.Obligation);
        }
        return new(travel, limit, constraint);
    }
}
