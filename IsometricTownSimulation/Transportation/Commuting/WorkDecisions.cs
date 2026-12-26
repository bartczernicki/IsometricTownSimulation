using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Residents;

namespace IsometricTownSimulation.Transportation.Commuting;

internal sealed partial class Commutes
{
    // Only ordinary vehicle commuters reach this point. Roster and emergency crews have
    // independent controllers and cannot lose a shift to an attendance draw.
    private static bool ReadyForWork(IntelligenceWorld brain, Resident n, Commute trip, double h)
    {
        var answer = brain.Attendance(n.Id, false, trip.Shift.StartHour, trip.Shift.EndHour,
            trip.Shift.StartHour - trip.Departure);
        trip.DelayHours = answer == "late" ? IntelligenceWorld.LateHours : 0;
        return answer != "absent" && h >= trip.Departure + trip.DelayHours;
    }

    private static void WorkBreak(IntelligenceWorld brain, Resident n, Commute trip, double h)
    {
        var middle = (trip.Shift.StartHour + trip.DelayHours + trip.Shift.EndHour) * .5;
        if (trip.BreakUntil != 0)
        {
            if (h >= middle && h < trip.BreakUntil) return;
            trip.BreakUntil = 0;
            if (trip.Intent?.Gesture is "eating" or "relaxing")
            {
                trip.Intent = trip.Intent with { Gesture = "working", Narrative = $"Working at {brain.Residents[n.Id].Workplace.Name}." };
                AssignCommute(brain, n.Id, trip);
            }
        }
        if (h < middle || h + .25 > trip.Shift.EndHour ||
            brain.Routines(n.Id)[RoutineKind.Break] != null) return;
        var choice = brain.BreakChoice(n.Id, false);
        if (choice == "continue") return;
        trip.BreakUntil = h + .25;
        trip.Intent = trip.Intent! with
        {
            Gesture = choice == "eat" ? "eating" : "relaxing",
            Narrative = choice == "eat" ? "Eating a packed lunch at work." : "Taking a short break at work."
        };
        AssignCommute(brain, n.Id, trip);
    }
}
