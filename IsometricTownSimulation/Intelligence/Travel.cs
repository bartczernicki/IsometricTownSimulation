using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Intelligence.Perception;
using IsometricTownSimulation.Transportation;

namespace IsometricTownSimulation.Intelligence;

public sealed partial class IntelligenceWorld
{
    internal TravelTimeEstimator? Travel { get; init; }
    internal Func<int, double, (string Name, double InSeconds)?>? NextObligation { get; init; }
    internal bool ClockAdvances => Travel?.ClockAdvances == true;

    private double? RemainingTravel(Mind m)
    {
        if (!m.Intent.Travelling || m.Partner != null || m.Stage == "Perform" && !m.OnDuty) return null;
        if (Travel != null) return Travel.Remaining(m.Identity.Id, m.Intent);
        return ObservationOf(m.Identity.Id) is { } o
            ? Distance(o.X, o.Z, m.Intent.DestinationX, m.Intent.DestinationZ) / .85 : null;
    }

    // Observe only during simulation steps. Reading commitment status must never extend it.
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

    private bool MakingProgress(Mind m, AgentSample o) =>
        o.Active && now - Math.Max(m.GoalStarted, m.LastProgress) < 20;

    private bool Feasible(Mind m, SemanticAffordance a, double distance) => Feasible(m, a, distance, hour);

    // Holding the town clock keeps the normal distance cost but removes the cost of
    // losing time in the day. The elapsed-time safety limit still applies below.
    private double CalendarTravel(Mind m, double distance) =>
        ClockAdvances ? Travel!.Estimate(m.Identity.Id, distance, m.Identity.VehicleId) : 0;

    // Emergency dispatch and mandatory duties have separate admission rules.
    private bool Feasible(Mind m, SemanticAffordance a, double distance, double atHour)
    {
        if (Travel is null || a.Activity == "assist") return true;
        var r = m.Identity;
        var travel = Travel.Estimate(r.Id, distance, r.VehicleId);
        var finish = travel + ActivityDuration.Estimate(a.Duration, r.Personality.Patience);
        // The execution guard covers the entire visit, including time spent at the venue.
        if (finish + TravelTimeEstimator.ArrivalBuffer > GoalTimeLimit) return false;
        if (!ClockAdvances) return true;
        if (a.Opens != 0 || a.Closes != 24)
        {
            var remaining = (a.Closes - atHour + 24) % 24 / TownSimulation.TownHoursPerSecond;
            if (finish > remaining) return false;
        }
        if (a.Activity is "work" or "deliver" || a.ResidentId == r.Id && a.Activity == "rest") return true;
        if (NextObligation?.Invoke(r.Id, atHour) is not { } due) return true;
        var target = due.Name == "Return home" ? r.Home : r.Workplace;
        var onward = Distance(a.X, a.Z, target.X, target.Z);
        var reserve = due.Name == "Return home" ? onward / 1.5 : Travel.Estimate(r.Id, onward, r.VehicleId);
        return finish + reserve + TravelTimeEstimator.ArrivalBuffer <= due.InSeconds;
    }
}
