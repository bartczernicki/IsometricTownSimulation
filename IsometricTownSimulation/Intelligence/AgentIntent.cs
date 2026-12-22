namespace IsometricTownSimulation.Intelligence;

public sealed record AgentIntent(string Activity, string Narrative, double DestinationX, double DestinationZ,
    bool Travelling, bool Inside, bool WantsVehicle, int? VehicleId, int? PartnerId, string? AffordanceId,
    string Gesture, double CommitmentUntil, IReadOnlyList<PlannedAction> Plan,
    double ActionProgress = 0, int? MailboxIndex = null, string CarriedItem = "");
