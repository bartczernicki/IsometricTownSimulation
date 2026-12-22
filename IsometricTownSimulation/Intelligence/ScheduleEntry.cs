namespace IsometricTownSimulation.Intelligence;

public sealed record ScheduleEntry(double StartHour, double EndHour, string Activity, double Importance);
