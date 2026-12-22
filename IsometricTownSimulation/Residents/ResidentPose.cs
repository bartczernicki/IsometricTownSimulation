using IsometricTownSimulation.Activities;
using IsometricTownSimulation.Intelligence;

namespace IsometricTownSimulation.Residents;

/// <summary>
/// Describes a resident’s appearance, movement, and current activity in a simulation snapshot.
/// </summary>
public sealed record ResidentPose(
    int Id,
    string Name,
    string Role,
    bool Female,
    double X,
    double Z,
    double Yaw,
    string State,
    double Phase,
    bool Active,
    bool Walking,
    bool Inside,
    double ActionProgress,
    int? VehicleId = null,
    string Activity = "",
    string Emotion = "",
    int Revision = 0,
    ResidentAppearance? Appearance = null,
    string CarriedItem = "",
    ActivityPose? Interaction = null);
