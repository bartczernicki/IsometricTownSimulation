using IsometricTownSimulation.Employment;
using IsometricTownSimulation.Events.Scheduled;
using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Layouts;

namespace IsometricTownSimulation.Residents;

/// <summary>
/// Tracks one person’s physical state, walking route, and interactions with buildings and vehicles.
/// The intelligence system supplies the goals that guide these movements.
/// </summary>
internal sealed class Resident
{
    public int Id, Node, DeliveryIndex;
    public string Name = "", Role = "", State = "idle", VisitStage = "";
    public bool Female, Walking, Crossing;
    public Point Position;
    public double Yaw, Pace, Phase, Wait, ActionProgress, ActionDuration;
    public double Aisle;
    public bool AtWorkstation;
    public double ConcertPace;
    private double paceTime, paceAmplitude, paceFactor = 1;

    // Use this step's time even when a travel estimate asks for the walking
    // speed between moves. Sleeping residents and drivers rarely need it.
    internal void BeginMovement(double elapsed, bool child)
    {
        paceTime = elapsed;
        paceAmplitude = child ? .14 : .08;
        paceFactor = 0;
    }

    private double PaceFactor
    {
        get
        {
            if (paceFactor != 0) return paceFactor;
            var rhythm = .65 * Math.Sin(paceTime * (.56 + .45 * Pace) + Id * 2.4)
                       + .35 * Math.Sin(paceTime * (.24 + .12 * Pace) + Id * 1.7);
            return paceFactor = 1 + paceAmplitude * rhythm;
        }
    }

    public double BriskPace => 1.15 + .44 * Pace;
    public double WalkingPace => Activity == "band" ? Math.Max(BriskPace, ConcertPace) :
        Activity is "evening" or "police" or "daypost" or "shopkeeper" ||
            Id == TownStaff.Publican && Activity == Nightlife.Site
        ? BriskPace : (Activity is "pupil" or "escort" or "recess" ? BriskPace : Pace) * PaceFactor;
    // Cached node arrays are shared and must stay unchanged. Each walker
    // advances its own slice in constant time. The lens and diagnostics
    // enumerate only that walker's remaining nodes.
    public ArraySegment<int> Path = ArraySegment<int>.Empty;
    public int GoalNode = -1;
    public Point? CachedGoalDestination;
    public int CachedGoalNode;
    public int? VehicleId;
    public string Activity = "";
    public int Revision;
    public TownLayout.ActivitySlot? Seat;
    public Point? CourtesyPoint;
    public double CourtesyUntil;
    public List<Point> Detour = [];
    public Point? DetourGoal;
    public double DetourRetry;
    public bool ReturningToCurb;
    public int WaitingCrossing = -1;
    public double CrossWaitBegan;
}
