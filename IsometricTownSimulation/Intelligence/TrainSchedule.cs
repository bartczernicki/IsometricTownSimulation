namespace IsometricTownSimulation.Intelligence;

public sealed record TrainSchedule(double NextHour, bool Arriving, double Until, double NextElapsed = 42);
