using IsometricTownSimulation.Events.Scheduled;
using IsometricTownSimulation.Geometry;

namespace IsometricTownSimulation;

public sealed partial class TownSimulation
{
    internal void CheckStrayRounds()
    {
        static void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }
        var pairs = new HashSet<(int, int)>();
        var runners = new HashSet<int>();
        var last = new Point[4];
        for (int tick = 0; tick <= 2 * Strays.NightCycle / FixedStep; tick++)
        {
            var time = tick * FixedStep;
            var poses = Enumerable.Range(0, 4).Select(id => Strays.StrayAt(id, time, false, 4)).ToArray();
            foreach (var pose in poses)
            {
                var here = new Point(pose.X, pose.Z);
                Check(double.IsFinite(pose.Yaw) && pose.Progress is >= 0 and <= 1, "Invalid stray pose");
                Check(!Courtesy.OnRoad(here) && (tick == 0 || here.Distance(last[pose.Id]) <= FixedStep * 2.76), "Unsafe stray shortcut");
                if (pose.X < 28.12) runners.Add(pose.Id);
                if (tick > 0 && (pose.X - 28.12) * (last[pose.Id].X - 28.12) <= 0)
                    Check(pose.Z is > 81.6 and < 82.8 or > 84.85, "Animal crossed a fence");
                last[pose.Id] = here;
            }
            if (poses.FirstOrDefault(s => s.Action == "swat") is { } cat)
            {
                var dog = poses.Single(s => s.Action == "feint");
                Check(dog.Kind == "dog" && cat.Kind == "cat" && dog.Progress == cat.Progress &&
                    Math.Abs(dog.Yaw - cat.Yaw) > 3, "Unpaired animal encounter");
                pairs.Add((cat.Id, dog.Id));
            }
            if (poses.FirstOrDefault(s => s.Action == "flee") is { } fleeing)
            {
                var dog = poses.Single(s => s.Action == "chase");
                Check(last[dog.Id].Distance(last[fleeing.Id]) is > .85 and < 1.4, "Dog overtook or lost the cat");
            }
        }
        Check(runners.Count == 4 && pairs.Count == 2, "Both pairs should explore the alley");
        Console.WriteLine("PASS · paired swats and chases, side gate and continuous routes");
    }
}
