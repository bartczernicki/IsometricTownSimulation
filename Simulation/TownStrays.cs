namespace Americana.Simulation;

public sealed partial class TownSimulation
{
    public sealed record StrayPose(int Id, string Kind, double X, double Z, double Yaw, string Action, double Progress);

    // The paths stay within the fenced wash yard. An animal pauses between
    // walks, turns toward its next destination and is always on the same
    // timeline as the town, including when the camera pauses for a visit.
    private readonly record struct StrayStop(double X, double Z, string Rest, double Seconds, bool Trot = false);
    private static readonly Point WashYard = new(33.25, 81.35);
    private static readonly StrayStop[][] Rounds =
    [
        // Two cats investigating opposite ends of a row of wash tubs.
        [
            new(29.75, 79.43, "stretch", 2), new(30.93, 80.84, "sniff", 3.4),
            new(30.26, 82.13, "sit", 3.6), new(29.23, 82.93, "groom", 5, true),
            new(29.27, 80.49, "sniff", 2)
        ],
        [
            new(31.66, 79.52, "groom", 2.6), new(32.37, 81.54, "sit", 3),
            new(31.73, 82.92, "play", 4.6, true), new(31.59, 81.82, "sniff", 1.4),
            new(32.54, 79.55, "nap", 6)
        ],
        // A terrier trots back from the tin water bowl. The hound waits.
        [
            new(34.12, 79.57, "sit", 2), new(34.06, 82.56, "drink", 3.25),
            new(35.17, 83.17, "play", 3.7, true), new(35.34, 80.88, "sniff", 1.45, true),
            new(34.34, 80.58, "stretch", 2)
        ],
        [
            new(36.52, 79.48, "stretch", 2.35), new(36.94, 82.93, "play", 4.2, true),
            new(36.62, 81.32, "sniff", 3.8), new(36.38, 79.42, "nap", 6)
        ]
    ];

    private static StrayPose StrayAt(int id, double t, bool rain)
    {
        var path = Rounds[id];
        var kind = id < 2 ? "cat" : "dog";
        // The open laundry shed is dry along the back of the yard.
        if (rain) return new(id, kind, path[0].X, 78.92, id % 2 == 0 ? .36 : -.42,
            id switch { 0 => "groom", 2 => "sit", _ => "nap" }, (t + id * .97) % 8 / 8);

        double Span(int i)
        {
            var stop = path[i];
            var next = path[(i + 1) % path.Length];
            var delta = new Point(next.X - stop.X, next.Z - stop.Z);
            return delta.Length / (stop.Trot ? 2.25 : 1.15);
        }
        double duration = 0;
        for (int i = 0; i < path.Length; i++) duration += path[i].Seconds + Span(i);
        var phase = (t + 1.87 * id) % duration;
        for (int i = 0; ; i++)
        {
            var a = path[i];
            var b = path[(i + 1) % path.Length];
            var walk = Span(i);
            if (i < path.Length - 1 && phase >= a.Seconds + walk)
            {
                phase -= a.Seconds + walk;
                continue;
            }
            var heading = Math.Atan2(b.X - a.X, b.Z - a.Z);
            if (phase < a.Seconds)
            {
                var prev = path[(i + path.Length - 1) % path.Length];
                var from = Math.Atan2(a.X - prev.X, a.Z - prev.Z);
                var turn = Math.IEEERemainder(heading - from, 2 * Math.PI);
                // The terrier takes a drink before turning from the water bowl.
                var delay = a.Rest == "drink" ? .72 * a.Seconds : 0;
                var yaw = from + turn * Math.Clamp((phase - delay) / .52, 0, 1);
                return new(id, kind, a.X, a.Z, yaw, a.Rest, phase / a.Seconds);
            }
            var u = (phase - a.Seconds) / walk;
            return new(id, kind, a.X + (b.X - a.X) * u, a.Z + (b.Z - a.Z) * u,
                heading, a.Trot ? "trot" : "walk", u);
        }
    }

    private StrayPose[] NightRounds()
    {
        var h = EveningHour(ClockHour);
        if (h is < 22 or >= 29.5) return [];
        var count = h switch
        {
            < 22.5 or >= 29 => 1,
            < 23 or >= 28.5 => 2,
            < 23.5 or >= 28 => 3,
            _ => 4
        };
        var poses = new StrayPose[count];
        for (int id = 0; id < count; id++) poses[id] = StrayAt(id, elapsed, Wet);
        return poses;
    }
}
