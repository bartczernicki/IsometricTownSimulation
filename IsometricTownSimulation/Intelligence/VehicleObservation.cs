namespace IsometricTownSimulation.Intelligence;

public sealed record VehicleObservation(int Id, int OwnerId, double X, double Z, double Speed, bool Active, bool Parked, bool Broken, string State,
    double Yaw = 0);
