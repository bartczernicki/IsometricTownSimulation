namespace IsometricTownSimulation.Intelligence;

public sealed record InspectorReport(string Id, string Name, string Occupation, string Behavior, string Reasoning,
    IReadOnlyList<InspectorSection> Sections, string? Destination = null, string[]? RecentMemories = null,
    string? StoryReason = null, string? HomeRoutine = null);
