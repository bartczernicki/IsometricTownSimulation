using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Transportation.Vehicles;

namespace IsometricTownSimulation.Events.Random;

/// <summary>
/// Tracks a driver checking a stalled vehicle, from stepping out to closing the hood.
/// The door and engine positions reserve the driver's path while the vehicle is stopped.
/// </summary>
internal sealed class Inspection(Car car, Point door, Point engine, double yaw)
{
    internal readonly Car Car = car;
    internal readonly Point Door = door, Engine = engine;
    internal readonly double Yaw = yaw;
    internal double Age, Hood, Progress;
    internal string Stage = "stepping out";
}
