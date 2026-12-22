namespace IsometricTownSimulation.Intelligence;

public sealed record AgentObservation(int Id, double X, double Z, bool Active, bool Moving, bool Inside, int? VehicleId, string MotionState);
