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

    /// <summary>Appends a route sample and records the distance and direction of the incoming segment.</summary>
    /// <param name="point">The next position on the route.</param>
    /// <param name="yaw">
    /// The heading in radians, or <see langword="null"/> to face the direction of travel.
    /// An opposing heading marks reverse travel.
    /// </param>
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

    /// <summary>Appends a straight segment, reusing the last sample if it is already at the start.</summary>
    /// <param name="a">The segment's starting position.</param>
    /// <param name="b">The segment's ending position.</param>
    public void AddLine(Point a, Point b) { if (samples.Count == 0 || samples[^1].Point.Distance(a) > .01) Add(a); Add(b); }

    /// <summary>
    /// Searches cumulative distances independently so a look-ahead query cannot change the result
    /// of a shorter movement query, even when several samples have the same distance.
    /// </summary>
    /// <param name="distance">The distance from the start of the route in meters.</param>
    /// <returns>The first sample index at or beyond the distance, or the sample count if none qualifies.</returns>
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

    /// <summary>Selects the portions of route segments that touch the requested distance interval.</summary>
    /// <param name="start">The beginning of the interval in meters along the route.</param>
    /// <param name="end">The end of the interval in meters along the route.</param>
    /// <returns>A sequence of clipped segment endpoints and headings for clearance checks.</returns>
    public RunRange SweptRuns(double start, double end) => new(this, Math.Max(1, LowerBound(start)), start, end);

    /// <summary>Interpolates the vehicle pose at a distance along a route with at least two samples.</summary>
    /// <param name="distance">Distance in meters from the route origin, clamped to the route length.</param>
    /// <returns>The position, heading in radians and reverse flag for the incoming segment.</returns>
    public (Point Position, double Yaw, bool Reversing) At(double distance)
    {
        distance = Math.Clamp(distance, 0, Length);
        var index = Math.Clamp(LowerBound(distance), 1, samples.Count - 1);
        var a = samples[index - 1]; var b = samples[index];
        var t = (distance - a.Distance) / Math.Max(.00001, b.Distance - a.Distance);
        return (a.Point + b.Delta * t, b.Yaw, b.Reversing);
    }
}
