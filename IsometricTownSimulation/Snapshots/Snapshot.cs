using IsometricTownSimulation.Animals;
using IsometricTownSimulation.Diagnostics;
using IsometricTownSimulation.Events;
using IsometricTownSimulation.Housing;
using IsometricTownSimulation.Layouts;
using IsometricTownSimulation.Rendering;
using IsometricTownSimulation.Residents;
using IsometricTownSimulation.Services.Fire;
using IsometricTownSimulation.Services.Fuel;
using IsometricTownSimulation.Transportation.Rail;
using IsometricTownSimulation.Transportation.Recovery;
using IsometricTownSimulation.Transportation.Vehicles;
using IsometricTownSimulation.Venues;

namespace IsometricTownSimulation.Snapshots;

/// <summary>
/// Captures the town at one instant, including the clock, residents, vehicles, places, and live events.
/// The browser and native checks use the same snapshot structure.
/// </summary>
public sealed record Snapshot(
    double Time,
    double Elapsed,
    string Weather,
    bool Paused,
    double Speed,
    CarPose[] Cars,
    ResidentPose[] Neighbors,
    DebugView? Debug = null,
    TrainPose? Train = null,
    TownLayout? Layout = null,
    ApartmentPose[]? Apartments = null,
    PlaceHours[]? Places = null,
    string[]? Signals = null,
    ServicePose? Service = null,
    LiveMoment[]? Moments = null,
    StrayPose[]? Strays = null,
    RecoveryPose[]? Repairs = null,
    GroundMark[]? GroundMarks = null,
    DogPose? Pepper = null,
    VisitorPose[]? Visitors = null,
    FirePose? Fire = null);
