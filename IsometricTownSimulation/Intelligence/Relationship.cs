namespace IsometricTownSimulation.Intelligence;

public sealed record Relationship(int OtherId, double Trust, double Affinity, int Conversations, double LastMet);
