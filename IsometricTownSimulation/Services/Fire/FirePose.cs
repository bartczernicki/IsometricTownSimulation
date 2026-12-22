using IsometricTownSimulation.Transportation.Vehicles;

namespace IsometricTownSimulation.Services.Fire;

/// <summary>
/// Reports the affected apartment, fire and rescue progress, and responding engines.
/// </summary>
public sealed record FirePose(string Site, int Unit, double Age, double Water, int Balcony, double Rescue, EnginePose[] Engines);
