using IsometricTownSimulation.Animals;
using IsometricTownSimulation.Geometry;
using static IsometricTownSimulation.TownSimulation;

namespace IsometricTownSimulation.Events.Scheduled;

/// <summary>
/// Stages the nightly gathering of cats and dogs in the wash yard.
/// The animals arrive and leave in stages, chase one another on dry nights,
/// and shelter under the laundry shed in the rain.
/// </summary>
internal static class Strays
{
    internal static readonly Point WashYard = new(33.25, 81.35);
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

    internal const double NightCycle = 100;
    private const double QuietRounds = 84, ChaseSpeed = 2.75;
    // Both animals trace the same curve by distance. The cat stays a body
    // length ahead around the two tight turns at the end of the fence.
    private static readonly Point[] ChaseTrail =
    [
        new(33.14, 82.35), new(31.76, 82.35), new(30.58, 84.04),
        new(30.13, 84.84), new(29.55, 85.06), new(27.83, 85.06),
        new(27.38, 84.62), new(27.38, 82.75), new(27.82, 82.23),
        new(29.62, 82.23), new(30.62, 82.35), new(33.14, 82.35)
    ];

    private static StrayPose ChaseAt(int id, string kind, double t, bool paired)
    {
        var cat = id < 2;
        var first = Rounds[id][0];
        var home = new Point(first.X, first.Z);
        var corner = new Point(cat ? 30.62 : 34.1, 82.35);
        var facing = cat ? Math.PI / 2 : -Math.PI / 2;
        var mark = ChaseTrail[cat ? 1 : 0];
        StrayPose Move(Point a, Point b, double u, string action)
        {
            var delta = b - a;
            var point = a + delta * u;
            return new(id, kind, point.X, point.Z, Math.Atan2(delta.X, delta.Z), action, u);
        }
        if (t < 3) return Move(home, corner, t / 3, "walk");
        if (t < 4) return Move(corner, mark, t - 3, "walk");
        if (t < 6.4)
            return new(id, kind, mark.X, mark.Z, facing,
                !paired ? "play" : cat ? "swat" : "feint", (t - 4) / 2.4);

        var distance = (t - 6.4) * ChaseSpeed;
        for (int i = cat ? 1 : 0; i < ChaseTrail.Length - (cat ? 2 : 1); i++)
        {
            var a = ChaseTrail[i];
            var b = ChaseTrail[i + 1];
            var length = a.Distance(b);
            if (distance < length) return Move(a, b, distance / length, !paired ? "trot" : cat ? "flee" : "chase");
            distance -= length;
        }
        // Peel off at separate points so the dog runs past as the cat
        // turns back toward the shed. Both return before the next round.
        var after = distance / ChaseSpeed;
        if (!cat && after < 1) return Move(mark, corner, after, "walk");
        var start = t - after + (cat ? 0 : 1);
        return Move(corner, home, (t - start) / (NightCycle - QuietRounds - start), "walk");
    }

    internal static StrayPose StrayAt(int id, double t, bool rain, int count)
    {
        var path = Rounds[id];
        var kind = id < 2 ? "cat" : "dog";
        // The open laundry shed is dry along the back of the yard.
        if (rain) return new(id, kind, path[0].X, 78.92, id % 2 == 0 ? .36 : -.42,
            id switch { 0 => "groom", 2 => "sit", _ => "nap" }, (t + id * .97) % 8 / 8);

        var cycle = (t + 56) % NightCycle;
        if (cycle >= QuietRounds)
        {
            var pair = (int)((t + 56) / NightCycle) % 2;
            if (id % 2 == pair) return ChaseAt(id, kind, cycle - QuietRounds, count > pair + 2);
            return new(id, kind, path[0].X, path[0].Z, id % 2 == 0 ? .36 : -.42,
                id < 2 ? "groom" : "sit", (cycle - QuietRounds) / (NightCycle - QuietRounds));
        }

        double Span(int i)
        {
            var stop = path[i];
            var next = path[(i + 1) % path.Length];
            var delta = new Point(next.X - stop.X, next.Z - stop.Z);
            return delta.Length / (stop.Trot ? 2.25 : 1.15);
        }
        double duration = 0;
        for (int i = 0; i < path.Length; i++) duration += path[i].Seconds + Span(i);
        // Fit complete laps between encounters. The four independent walks
        // always meet their original positions, without any snapshot jump.
        var phase = cycle / QuietRounds * Math.Round(QuietRounds / duration) * duration % duration;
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

    internal static StrayPose[] NightRounds(double hour, double elapsed, bool wet)
    {
        var h = EveningHour(hour);
        if (h is < 22 or >= 29.5) return [];
        var count = h switch
        {
            < 22.5 or >= 29 => 1,
            < 23 or >= 28.5 => 2,
            < 23.5 or >= 28 => 3,
            _ => 4
        };
        var poses = new StrayPose[count];
        for (int id = 0; id < count; id++) poses[id] = StrayAt(id, elapsed, wet, count);
        return poses;
    }
}
