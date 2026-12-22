using IsometricTownSimulation.Events.Scheduled;

namespace IsometricTownSimulation.Transportation.Rail;

/// <summary>
/// Shares the scheduled train's position and platform timing with the town,
/// its residents and the renderer.
/// </summary>
public static partial class TrainSchedule
{
    public static double StopProgress(double elapsed) => Train.StopProgress(elapsed);

    public static Pose Sample(double elapsed) => Train.Sample(elapsed);
}
