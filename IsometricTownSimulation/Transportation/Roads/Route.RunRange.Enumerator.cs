using IsometricTownSimulation.Geometry;

namespace IsometricTownSimulation.Transportation.Roads;

internal sealed partial class Route
{
    public readonly partial struct RunRange
    {
        /// <summary>
        /// Clips each traversed segment to the requested distance range and exposes its heading.
        /// </summary>
        public struct Enumerator(Route route, int index, double start, double end)
        {
            public (Point A, Point B, double Yaw) Current { get; private set; }

            /// <summary>Clips the next nonzero segment to the requested interval, including endpoint contact.</summary>
            /// <returns><see langword="true"/> if a clipped segment is available in <see cref="Current"/>.</returns>
            public bool MoveNext()
            {
                while (index < route.samples.Count)
                {
                    var a = route.samples[index - 1]; var b = route.samples[index++];
                    // Include runs touching either endpoint. Only a repeated
                    // sample is skipped, even if clipping gives a point.
                    if (a.Distance > end) return false;
                    var length = b.Distance - a.Distance;
                    if (length < 1e-9) continue;
                    var from = Math.Clamp((start - a.Distance) / length, 0, 1);
                    var to = Math.Clamp((end - a.Distance) / length, 0, 1);
                    Current = (a.Point + b.Delta * from, a.Point + b.Delta * to, b.Yaw);
                    return true;
                }
                return false;
            }
        }
    }
}
