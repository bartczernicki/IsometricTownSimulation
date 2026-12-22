namespace IsometricTownSimulation.Intelligence;

public sealed record ResidentIdentity(int Id, string Name, string Occupation, SemanticAddress Home,
    SemanticAddress Workplace, Personality Personality, int? VehicleId, string Role,
    string HomePlaceId = "", int HomeUnit = 0, ResidentAppearance? Appearance = null);
