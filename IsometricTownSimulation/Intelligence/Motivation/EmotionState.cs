namespace IsometricTownSimulation.Intelligence.Motivation;

/// <summary>
/// Stores a resident's current emotional state during simulation updates.
/// </summary>
/// <param name="Valence">How pleasant the resident feels, from -1 (negative) to 1 (positive).</param>
/// <param name="Arousal">How activated the resident feels, from 0 (calm) to 1 (highly activated).</param>
/// <param name="Stress">How much strain the resident feels, from 0 (low) to 1 (high).</param>
/// <remarks>
/// The simulation updates these values as needs change and in response to events such as
/// conversations and disputes. Each resident's mind stores this value directly. API calls
/// and save data use the public <see cref="Emotion"/> record.
/// </remarks>
internal readonly record struct EmotionState(double Valence, double Arousal, double Stress)
{
    public EmotionState(Emotion source) : this(source.Valence, source.Arousal, source.Stress) { }

    public Emotion ToRecord() => new(Valence, Arousal, Stress);
}
