namespace IsometricTownSimulation.Events.Scheduled;

/// <summary>A stop on an animal’s nightly route, with a resting action, duration, and pace to the next stop.</summary>
internal readonly record struct StrayStop(double X, double Z, string Rest, double Seconds, bool Trot = false);
