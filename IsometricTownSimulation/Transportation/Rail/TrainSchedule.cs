using IsometricTownSimulation.Events.Scheduled;

namespace IsometricTownSimulation.Transportation.Rail;

/// <summary>
/// Shares the scheduled train's position and platform timing with the town,
/// its residents and the renderer.
/// </summary>
public static partial class TrainSchedule
{
    /// <summary>Measures how much of the current cycle's platform stop has elapsed.</summary>
    /// <param name="elapsed">Elapsed simulation seconds, independent of changes to the town clock.</param>
    /// <returns>A fraction from zero before arrival to one at and after departure.</returns>
    public static double StopProgress(double elapsed) => Train.StopProgress(elapsed);

    /// <summary>Evaluates the train's approach, platform stop or departure on its repeating schedule.</summary>
    /// <param name="elapsed">Elapsed simulation seconds, independent of changes to the town clock.</param>
    /// <returns>The train's horizontal position, velocity, visibility and phase at that instant.</returns>
    public static Pose Sample(double elapsed) => Train.Sample(elapsed);
}
