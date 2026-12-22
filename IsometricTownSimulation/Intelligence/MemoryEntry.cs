namespace IsometricTownSimulation.Intelligence;

public sealed record MemoryEntry(double At, string Kind, string Text, int? OtherId, string? EventId, double Salience,
    DecisionMemory? Decision = null);
