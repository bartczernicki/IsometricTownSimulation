using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Transportation.Roads;
using IsometricTownSimulation.Transportation.Vehicles;

namespace IsometricTownSimulation.Transportation.Recovery;

/// <summary>
/// Tracks a disabled vehicle from the initial call through towing, repair, and collection by its owner.
/// </summary>
internal sealed class Recovery(Car motor, TownEvent call, int slot, Lane lane, Lane continuation)
{
    public readonly Car Motor = motor;
    public readonly TownEvent Call = call;
    public readonly int Slot = slot;
    public readonly Lane Lane = lane, Continuation = continuation;
    public readonly Point Destination = new(motor.TripX, motor.TripZ);
    public double Z => Slot == 0 ? 26.3 : 29.7;
    public RecoveryStage Stage;
    public bool BlocksTraffic => Stage <= RecoveryStage.Hitching;
    public double Since, Door, Tail;
    public BodyHull? WaitingForWalker;
}
