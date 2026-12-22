using IsometricTownSimulation.Geometry;

namespace IsometricTownSimulation.Transportation.Roads;

/// <summary>
/// Stores a vehicle’s path and junction stops. Samples provide its position and heading at a given
/// travel distance and the segments it crosses during a maneuver.
/// </summary>
internal sealed partial class Route
{
    private readonly List<Sample> samples = [];
    public List<Stop> Stops { get; } = [];
    public double AccelerateUntil;
    public double Length { get; private set; }
    public void Add(Point point, double? yaw = null)
    {
        // Samples are append-only. Store the incoming segment's heading and
        // direction once for motion, look-ahead and swept clearance queries.
        // A parking curve can supply a heading opposite to its travel.
        var delta = samples.Count == 0 ? default : point - samples[^1].Point;
        Length += delta.Length;
        var reversing = yaw.HasValue && delta.X * Math.Sin(yaw.Value) + delta.Z * Math.Cos(yaw.Value) < 0;
        samples.Add(new(point, Length, delta, yaw ?? Math.Atan2(delta.X, delta.Z), reversing));
    }
    public void AddLine(Point a, Point b) { if (samples.Count == 0 || samples[^1].Point.Distance(a) > .01) Add(a); Add(b); }
    // Find the first sample at or beyond the query, including duplicate
    // distances. Independent searches let a look-ahead query run before a
    // shorter movement query without advancing a shared cursor.
    private int LowerBound(double distance)
    {
        var lo = 0;
        var hi = samples.Count;
        while (lo < hi)
        {
            var mid = lo + (hi - lo) / 2;
            if (samples[mid].Distance < distance) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }
    public RunRange SweptRuns(double start, double end) => new(this, Math.Max(1, LowerBound(start)), start, end);
    public (Point Position, double Yaw, bool Reversing) At(double distance)
    {
        distance = Math.Clamp(distance, 0, Length);
        var index = Math.Clamp(LowerBound(distance), 1, samples.Count - 1);
        var a = samples[index - 1]; var b = samples[index];
        var t = (distance - a.Distance) / Math.Max(.00001, b.Distance - a.Distance);
        return (a.Point + b.Delta * t, b.Yaw, b.Reversing);
    }
}
