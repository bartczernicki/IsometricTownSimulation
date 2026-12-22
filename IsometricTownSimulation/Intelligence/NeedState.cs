namespace IsometricTownSimulation.Intelligence;

// A mind owns these values inline. Replacing both on each tick allocates no objects.
// Keep the public records at the API and save boundaries, including the original defaults.
internal readonly record struct NeedState(double Hunger, double Fatigue, double Social, double Stimulation,
    double Safety, double WorkObligation = .2, double Comfort = .2)
{
    public NeedState(Needs source) : this(source.Hunger, source.Fatigue, source.Social, source.Stimulation,
        source.Safety, source.WorkObligation, source.Comfort) { }

    public Needs ToRecord() => new(Hunger, Fatigue, Social, Stimulation, Safety, WorkObligation, Comfort);
}
