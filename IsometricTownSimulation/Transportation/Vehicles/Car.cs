using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Transportation.Roads;

namespace IsometricTownSimulation.Transportation.Vehicles;

/// <summary>
/// Tracks a vehicle’s route, motion, occupants, and parking state as it travels through town.
/// </summary>
internal sealed class Car
{
    public int Id, Node;
    public string Kind = "sedan", Status = "";
    public Point Position;
    public double Yaw, Velocity, Cruise, Distance, StopTime, Turn, NextPark, ParkRemaining, ParkOffset;
    public bool Parking, Pending;
    public bool Trip, Broken, Reversing;
    public bool AwaitingBay;
    public int CurrentBay = -1, TargetBay = -1;
    public int BlockedBy = -1;
    public double RetryAt;
    public double AwaitingSince = -1;
    public int Revision;
    public int OwnerId = -1, DestinationNode = -1;
    public double TripX, TripZ, Boarding, StayUntil;
    public double DepartureEnd;
    public double ParkingStart, ManeuverStart, ManeuverUntil, ManeuverRetry;
    public HashSet<int> Occupants = [];
    public Route Route = new();
    public HashSet<int> Passed = [];
}
