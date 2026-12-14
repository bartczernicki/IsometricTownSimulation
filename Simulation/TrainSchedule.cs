namespace Americana.Simulation;

public static class TrainSchedule
{
    public enum Phase { Arriving, AtPlatform, Departing }
    public readonly record struct Pose(double X, double Velocity, bool Visible, Phase State);
    public static double StopProgress(double elapsed) => Math.Clamp((elapsed % 120 - 42) / 23, 0, 1);

    public static Pose Sample(double elapsed)
    {
        var cycle = elapsed % 120;
        var arrival = Math.Min(1, cycle / 42); var departure = Math.Max(0, (cycle - 65) / 55);
        var x = cycle < 42 ? -80 + 66 * (2 * arrival - arrival * arrival) : cycle < 65 ? -14 : -14 + 154 * departure * departure;
        return new(x, cycle < 42 ? 132 / 42 * (1 - arrival) : cycle < 65 ? 0 : 308 / 55 * departure,
            x < 88, cycle < 42 ? Phase.Arriving : cycle < 65 ? Phase.AtPlatform : Phase.Departing);
    }
}
