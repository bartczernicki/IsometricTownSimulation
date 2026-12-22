namespace IsometricTownSimulation.Intelligence;

public sealed record NeedDelta(double Hunger = 0, double Fatigue = 0, double Social = 0, double Stimulation = 0,
    double Safety = 0, double WorkObligation = 0, double Comfort = 0);
