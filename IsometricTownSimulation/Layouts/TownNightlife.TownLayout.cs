namespace IsometricTownSimulation.Layouts;

public sealed partial record TownLayout
{
    public IReadOnlyList<Station> Tavern => Club;
    public IReadOnlyList<Station> Press => Newsroom;
    internal static readonly Station[] Club =
    [
        new("bartender", -2.95, -1.54, 0),
        new("piano", 4.4, -.91, Math.PI),
        new("toast", -3.54, .37, Math.PI), new("toast", -2.26, .37, Math.PI),
        new("supper", 3.06, .98, Math.PI / 2), new("supper", 4.76, .98, -Math.PI / 2),
        new("toast", -4.82, .37, Math.PI), new("toast", -.98, .37, Math.PI),
        new("supper", .92, -1.12, Math.PI / 2), new("supper", 2.62, -1.12, -Math.PI / 2),
        new("swingdance", 1.08, .98, Math.PI / 2), new("swingdance", 2.04, .98, -Math.PI / 2)
    ];
    internal static readonly Station[] Studio =
    [
        new("swingdance", -3.5, 1, Math.PI/2), new("swingdance", -2.5, 1, -Math.PI/2),
        new("swingdance", 2.5, 1, Math.PI/2), new("swingdance", 3.5, 1, -Math.PI/2),
        new("swingdance", -.5, 4, Math.PI/2), new("swingdance", .5, 4, -Math.PI/2)
    ];
    internal static readonly Station[] Newsroom =
    [
        new("printing", -3.51, .39, Math.PI),
        new("bundling", -1.67, 1.19, Math.PI),
        new("typing", 1.92, -1.64, 0),
        new("typing", 3.69, -1.64, 0),
        new("bundling", 3.94, 1.12, Math.PI)
    ];
}
