namespace IsometricTownSimulation.Intelligence;

public sealed record KnownInformation(string EventId, double Learned, int? SourceId, double Confidence);
