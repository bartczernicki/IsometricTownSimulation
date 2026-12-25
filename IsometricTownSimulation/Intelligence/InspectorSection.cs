namespace IsometricTownSimulation.Intelligence;

public sealed record InspectorSection(string Title, IReadOnlyList<InspectorRow> Rows)
{
    internal const string LiveChoices = "Live choices";
    internal const string RememberedDecisions = "Remembered decisions";
}
