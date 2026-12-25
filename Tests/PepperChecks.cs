using IsometricTownSimulation.Animals;
using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Housing;

namespace IsometricTownSimulation;

public sealed partial class TownSimulation
{
    internal void CheckPepper()
    {
        static void Check(bool value, string message)
        {
            if (!value) throw new InvalidOperationException(message);
        }
        Configure("eventFrequency", 0);
        Configure("speed", 4);
        var owner = neighbors[Pepper.DogOwner];
        var sniffed = false;
        var marked = false;
        var caughtUp = false;
        var crossing = false;
        var minLead = 0.0;
        var maxLead = 0.0;
        var maxGap = 0.0;
        var stops = 0;
        DogPose? prior = null;
        for (int tick = 0; tick < 1800; tick++)
        {
            var s = Advance(.05);
            var p = s.Pepper;
            if (s.Neighbors[Pepper.DogOwner].Inside) Check(p == null, "Pepper stayed outside after going inside");
            if (p == null) { prior = null; continue; }
            var position = new Point(p.X, p.Z);
            var gap = position.Distance(owner.Position);
            maxGap = Math.Max(maxGap, gap);
            Check(gap < 4, $"Lost the owner at {s.Time} ({gap})");
            if (prior != null)
            {
                var traveled = new Point(prior.X, prior.Z).Distance(position);
                Check(traveled <= .58 && p.Distance + 1e-6 >= prior.Distance + traveled, "Invalid stride distance");
            }
            if (owner.Crossing)
            {
                Check(p.Action is not ("mark" or "sniff" or "turn"), "Pepper stopped in a crossing");
                crossing = true;
            }
            if (owner.Walking && !owner.Crossing)
            {
                var delta = position - owner.Position;
                var ahead = delta.X * Math.Sin(owner.Yaw) + delta.Z * Math.Cos(owner.Yaw);
                minLead = Math.Min(minLead, ahead);
                maxLead = Math.Max(maxLead, ahead);
            }
            if (p.Action is "mark" or "sniff")
            {
                Check(!owner.Walking && !Courtesy.OnRoad(position) && !owner.Crossing, "Unsafe stop");
                Check(Pepper.Companion!.Scent.HasValue && Math.Abs(Pepper.Companion.Scent.Value.Distance(position) - .92) < .02, "Missed target");
                if (p.Action == "sniff") sniffed = true;
                if (p.Action == "mark" && prior?.Action != "mark")
                {
                    Check(sniffed && prior?.Action == "turn", "Skipped sniff or turn");
                    marked = true;
                    stops++;
                    Configure("paused", true);
                    Check(Advance(.25).Pepper == p, "Pause changed the stop");
                    Configure("paused", false);
                }
            }
            if (marked && p.Action == "trot" && gap < 1.1) caughtUp = true;
            prior = p;
            if (caughtUp && crossing && tick >= 600) break;
        }
        Console.WriteLine($"Pepper: {stops} stops, max gap {maxGap:F2}, lead {minLead:F2} to {maxLead:F2}, crossing {crossing}, caught up {caughtUp}");
        Check(sniffed && marked && caughtUp && crossing && minLead < -.3 && maxLead > .3, "Missing dog walk behavior");
        // Put the owner back on the sidewalk near a hydrant after the park walk.
        Configure("traffic", 0);
        Configure("time", 11);
        Configure("weather", "rain");
        Advance(0);
        Schedule.RemoveDuty(owner.Id);
        Intelligence!.ReleaseDuty(owner.Id);
        owner.VisitStage = "";
        owner.Crossing = false;
        Homes.ResetJourney(owner);
        owner.Position = new(-25.1, -28.3);
        owner.Yaw = 0;
        owner.Walking = true;
        Pepper.Step();
        var hydrant = Layout.Hydrants[0];
        Check(Pepper.Companion?.Scent == new Point(hydrant.X, hydrant.Z), "Missed nearby hydrant");
        for (int i = 0; i < 100 && Pepper.Companion?.Action != "mark"; i++)
        {
            Check(Pepper.HoldForPepper(owner), "Owner left during sniff");
            Pepper.Step();
        }
        Check(Pepper.Companion?.Action == "mark" && Pepper.ScentCooldown >= 45, "Missing hydrant stop or recovery");
        Configure("time", 18);
        Check(Advance(0).Pepper == null, "A clock jump retained a scent");
        Configure("people", Pepper.DogOwner);
        Check(Advance(0).Pepper == null, "Missing owner left a dog");
    }
}
