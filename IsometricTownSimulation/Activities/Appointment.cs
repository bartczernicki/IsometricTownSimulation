using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Venues;

namespace IsometricTownSimulation.Activities;

/// <summary>Tracks one resident’s current duty, destination, and progress through the activity.</summary>
internal sealed class Appointment(int actor, string kind, string site, Point target, double yaw, double start)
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
}
