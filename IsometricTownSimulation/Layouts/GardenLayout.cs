namespace IsometricTownSimulation.Layouts;

public sealed record GardenLayout(GardenPoint[] Path, GardenBench[] Benches)
{
    internal static readonly GardenLayout North = new(
        [new(-14.9, 100), new(-12.2, 100), new(-10.4, 99.35),
         new(-8.5, 98.7), new(-6.5, 98.7), new(-4.5, 98.7), new(-2.5, 99.35),
         new(0, 100), new(2.5, 100.65), new(4.5, 101.3), new(6.5, 101.3),
         new(8.5, 101.3), new(10.4, 100.65), new(12.2, 100), new(14.9, 100)],
        [new("bench-6", -6.5, 97.7, 0), new("bench-7", 6.5, 102.3, Math.PI)]);
}
