namespace IsometricTownSimulation.Layouts;

public sealed record GardenBench(string Id, double X, double Z, double Yaw)
{
    // The backrest extends .32 from center plus half of its .12 board.
    internal WalkingObstacle Footprint => Math.Abs(Math.Sin(Yaw)) > .5
        ? new(Id, X, Z, .38, 1.5)
        : new(Id, X, Z, 1.5, .38);

    internal static readonly GardenBench[] Platform =
        [new("station-bench-0", -39, -47.1, Math.PI), new("station-bench-1", -27, -47.1, Math.PI)];

    // The renderer, reserved seats and walking footprints share the same orientation.
    internal static readonly GardenBench[] Square =
    [
        new("bench-0", -6, 5, 0), new("bench-1", 7, 6, 0), new("bench-2", 7, -6, Math.PI),
        new("bench-3", -8, 10, 0), new("bench-4", 10, 2, Math.PI / 2), new("bench-5", -10, 2, -Math.PI / 2)
    ];
}
