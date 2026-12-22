namespace IsometricTownSimulation.Intelligence;

public sealed record Needs(double Hunger, double Fatigue, double Social, double Stimulation, double Safety,
    double WorkObligation = .2, double Comfort = .2);
