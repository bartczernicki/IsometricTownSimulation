namespace IsometricTownSimulation.Transportation.Rail;

public static partial class TrainSchedule
{
    /// <summary>Describes the train's motion, visibility and phase at one instant.</summary>
    public readonly record struct Pose(double X, double Velocity, bool Visible, Phase State);
}
