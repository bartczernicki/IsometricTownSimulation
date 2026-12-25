using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Transportation.Parking;

namespace IsometricTownSimulation.Services.Police;

/// <summary>
/// Tracks an assignment and reserves its officer, vehicle, and cells. A shift change must keep
/// the driver and passengers together while the wagon is moving.
/// </summary>
internal sealed class PoliceRun(int officer, ParkingBay curb)
{
    public int Officer = officer;
    public ParkingBay Curb = curb;
    public PoliceStage Stage;
    public TownEvent? Incident;
    public int[] People = [];
    public Point OfficerMark;
    public Point[] Marks = [];
    public double Ready = -1, FightStart = -1, NextAudience;
    public double SecuredAt = -1;
    public bool Redirecting, FootResponse;
    public int KnockedOut = -1;
    public readonly Dictionary<int, Point> Spectators = [];
    public void Begin(PoliceStage stage) { Stage = stage; Ready = -1; }

    /// <summary>
    /// Tracks a continuous wait at the current stage and restarts the timer if anyone leaves.
    /// </summary>
    /// <param name="together">Whether everyone required for this stage is in place.</param>
    /// <param name="now">The current elapsed simulation time in seconds.</param>
    /// <param name="seconds">The uninterrupted wait required before advancing, in seconds.</param>
    /// <returns><see langword="true"/> once the group has stayed together for the required duration.</returns>
    public bool Held(bool together, double now, double seconds)
    {
        if (!together) Ready = -1;
        else if (Ready < 0) Ready = now;
        return Ready >= 0 && now - Ready >= seconds;
    }
}
