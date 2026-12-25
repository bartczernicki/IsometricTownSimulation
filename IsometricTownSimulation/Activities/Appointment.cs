using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Venues;

namespace IsometricTownSimulation.Activities;

/// <summary>Tracks one resident’s current duty, destination, and progress through the activity.</summary>
internal sealed class Appointment(int actor, string kind, string site, Point target, double yaw, double start,
    DecisionType type, DecisionTrigger trigger)
{
    public readonly int Actor = actor;
    public string Kind = kind;
    public readonly string Site = site;
    public Point Target = target;
    public double Yaw = yaw;
    public double Started = start;
    public Point? Meeting;
    public bool Playground;
    public bool HasTray;
    public int MealHour;
    public bool Returning;
    public double LeaveHome;
    public bool Remembered;
    public Visit? Visit;
    public NightWalk? WalkHome;
    public AgentIntent? LastIntent;
    public double Arrived = -1;
    public int Guide = -1;
    public int Slot;
    public bool Inside;
    public string Pose = "";
    public double Progress;
    public string Key => $"{Kind}/{Site}/{Actor}/{Started:R}";

    // Arrived can reset between legs of the same assignment, for instance on the mail route.
    private bool attended;

    /// <summary>Records attendance across multiple legs and assigns the current stage to the resident.</summary>
    /// <param name="brain">Decision model tracking the duty and its history.</param>
    /// <param name="intent">Movement or activity the resident should perform next.</param>
    internal void Assign(IntelligenceWorld brain, AgentIntent intent)
    {
        attended |= Arrived >= 0 || Kind == "server" && Inside;
        brain.Assign(Actor, intent, this, type, trigger);
    }

    /// <summary>
    /// Ends the duty and records whether it was interrupted, abandoned, or completed after arrival.
    /// </summary>
    /// <param name="brain">Decision model that owns the resident’s assignment.</param>
    /// <param name="interrupted">Whether a clock or population change cut the appointment short.</param>
    /// <param name="wet">Whether rain ended an outdoor garden or concert activity.</param>
    internal void Release(IntelligenceWorld brain, bool interrupted, bool wet)
    {
        if (interrupted)
            brain.ReleaseDuty(Actor, this, DecisionOutcome.Interrupted, "The clock or population changed during the appointment.");
        else if (wet && Kind is "garden" or "band" or "audience")
            brain.ReleaseDuty(Actor, this, DecisionOutcome.Abandoned, "Rain ended the outdoor event.");
        else if (attended || Arrived >= 0)
            brain.ReleaseDuty(Actor, this, DecisionOutcome.Completed, "The appointment ended after the resident arrived.");
        else
            brain.ReleaseDuty(Actor, this, DecisionOutcome.Abandoned, "The appointment ended before the resident arrived.");
    }
}
