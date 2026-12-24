namespace IsometricTownSimulation.Transportation.Vehicles;

/// <summary>
/// Describes a resident vehicle’s position, motion, and visible activity in a simulation snapshot.
/// </summary>
public sealed record CarPose(int Id, string Kind, double X, double Z, double Yaw, double Velocity,
    string Status, bool Active, double Turn, int OwnerId = -1, int[]? Occupants = null,
    bool Broken = false, int Revision = 0, double Hood = 0, bool Driving = false, bool Responding = false, bool Boarding = false,
    bool Frustrated = false);
