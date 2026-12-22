namespace IsometricTownSimulation.Intelligence.Motivation;

/// <summary>
/// Stores a resident's seven needs as values between zero and one. Higher values
/// indicate a stronger need, such as greater hunger or a greater need for comfort.
/// </summary>
/// <remarks>
/// Each mind holds this value directly to avoid allocating a new object each tick.
/// The public API and saved histories use the <see cref="Needs"/> record.
/// </remarks>
internal readonly record struct NeedState(double Hunger, double Fatigue, double Social, double Stimulation,
    double Safety, double WorkObligation = .2, double Comfort = .2)
{
    public NeedState(Needs source) : this(source.Hunger, source.Fatigue, source.Social, source.Stimulation,
        source.Safety, source.WorkObligation, source.Comfort) { }

    public Needs ToRecord() => new(Hunger, Fatigue, Social, Stimulation, Safety, WorkObligation, Comfort);
}
