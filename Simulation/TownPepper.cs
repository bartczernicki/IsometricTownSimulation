namespace Americana.Simulation;

public sealed partial record TownLayout
{
    // Only fixed plantings can be shared with navigation. Random verge trees
    // can be omitted by the scenery builder.
    public sealed record TreeSite(double X, double Z, double Height);
    internal static readonly TreeSite[] ParkPlantings =
        [new(-10.5, 6.5, 5.1), new(10.9, -5, 4.1), new(-11, -11, 4.5), new(10.8, 8, 4.6)];
    internal static readonly GardenPoint[] NorthPlantings =
        [new(-15.5, 53), new(-15.5, 58), new(-33, 99.4), new(15.5, 53), new(15.5, 58), new(33, 99.4)];
    internal static readonly GardenPoint[] StreetHydrants =
        [new(-25, -26), new(-25, 26), new(27.6, -26), new(28.24, 33.29)];
    public IReadOnlyList<TreeSite> SquareTrees => ParkPlantings;
    public IReadOnlyList<GardenPoint> DistrictTrees => NorthPlantings;
    public IReadOnlyList<GardenPoint> Hydrants => StreetHydrants;
}

public sealed partial class TownSimulation
{
    public sealed record DogPose(double X, double Z, double Yaw, string Action, double Progress, double Distance);
    private const int DogOwner = 10;
    private const double SniffSeconds = 1.8, TurnSeconds = .35, MarkSeconds = 1.65;
    private sealed class Companion(Neighbor owner)
    {
        public Point Position = owner.Position;
        public double Yaw = owner.Yaw, Distance, Age;
        public string Action = "idle";
        public Point? Scent;
        public Point Stand;
    }

    private Companion? pepper;
    private double scentCooldown;
    private int scentStops;

    private void ResetPepper()
    {
        pepper = null;
        scentCooldown = 0;
        scentStops = 0;
    }

    private DogPose? PepperPose()
    {
        if (pepper is not { } dog || DogOwner >= population) return null;
        var progress = dog.Action switch
        {
            "sniff" => dog.Age / SniffSeconds,
            "mark" => (dog.Age - SniffSeconds - TurnSeconds) / MarkSeconds,
            _ => 0
        };
        return new(dog.Position.X, dog.Position.Z, dog.Yaw, dog.Action, progress, dog.Distance);
    }

    private bool HoldForPepper(Neighbor n)
    {
        if (n.Id != DogOwner || pepper is not { Scent: not null } dog || n.Crossing ||
            n.WaitingCrossing >= 0 || n.CourtesyPoint.HasValue || duties.ContainsKey(n.Id)) return false;
        var look = dog.Position - n.Position;
        n.Yaw = Math.Atan2(look.X, look.Z);
        n.Walking = false;
        n.State = "Waiting for Pepper";
        return true;
    }

    private void StepPepper()
    {
        var owner = neighbors[DogOwner];
        if (DogOwner >= population || owner.VehicleId.HasValue || owner.VisitStage.Length > 0 ||
            GetActivity(DogOwner) != null)
        {
            pepper = null;
            return;
        }
        var forward = new Point(Math.Sin(owner.Yaw), Math.Cos(owner.Yaw));
        var side = new Point(forward.Z, -forward.X);
        if (pepper == null || pepper.Position.Distance(owner.Position) > 5)
        {
            pepper = new(owner);
            var beside = owner.Position + side * .62;
            if (ClearScenePath(owner.Position, beside)) pepper.Position = beside;
        }
        var dog = pepper;
        var crossing = owner.Crossing || owner.WaitingCrossing >= 0 || owner.ReturningToCurb;
        if (owner.Walking) scentCooldown -= FixedStep;
        if (crossing || owner.CourtesyPoint.HasValue || duties.ContainsKey(owner.Id) || OnRoad(owner.Position))
            dog.Scent = null;
        else if (dog.Scent == null && scentCooldown <= 0 && owner.Walking)
            FindScent(dog, owner);

        if (dog.Scent is { } scent)
        {
            if (!WalkingBodyClear(dog.Position, dog.Stand, NearbyCars(dog.Position, 9), .24))
                dog.Scent = null;
            else if (dog.Position.Distance(dog.Stand) > .01)
            {
                MovePepper(dog, dog.Stand, 1.95);
                return;
            }
            else
            {
                var direction = scent - dog.Position;
                var yaw = Math.Atan2(direction.X, direction.Z);
                dog.Age += FixedStep;
                if (dog.Age < SniffSeconds)
                {
                    dog.Action = "sniff";
                    TurnPepper(dog, yaw);
                    return;
                }
                // Present the right flank to the trunk before lifting a leg.
                TurnPepper(dog, yaw - Math.PI / 2);
                if (dog.Age < SniffSeconds + TurnSeconds) { dog.Action = "turn"; return; }
                if (dog.Age < SniffSeconds + TurnSeconds + MarkSeconds) { dog.Action = "mark"; return; }
                dog.Scent = null;
            }
        }

        // Stay alongside in a crossing. On pavement a changing lead and a
        // limited pursuit speed let the owner overtake Pepper and vice versa.
        var lead = crossing ? 0 : owner.Walking ? .83 * Math.Sin(elapsed * 1.13) - .15 : -.34;
        var target = owner.Position + forward * lead + side * (crossing ? .48 : .65);
        if (!crossing && !ClearScenePath(owner.Position, target))
        {
            target = owner.Position + forward * lead - side * .56;
            if (!ClearScenePath(owner.Position, target)) target = owner.Position;
        }
        if (!WalkingBodyClear(dog.Position, target, NearbyCars(owner.Position, 8), .22)) target = owner.Position;
        var gap = dog.Position.Distance(target);
        if (gap > .035) MovePepper(dog, target, Math.Clamp(4 * gap, .45, 2.85));
        else
        {
            dog.Action = "idle";
            TurnPepper(dog, owner.Yaw);
        }
    }

    private void FindScent(Companion dog, Neighbor owner)
    {
        // Retry only after some walking. The cooldown doesn't run while the
        // owner waits at a light or stands chatting.
        scentCooldown = .5;
        foreach (var h in TownLayout.StreetHydrants) if (TryVisit(new(h.X, h.Z), 3)) return;
        foreach (var tree in TownLayout.ParkPlantings) if (TryVisit(new(tree.X, tree.Z), 4.4)) return;
        foreach (var tree in TownLayout.NorthPlantings) if (TryVisit(new(tree.X, tree.Z), 3)) return;

        bool TryVisit(Point scent, double reach)
        {
            var direction = owner.Position - scent;
            if (direction.Length < 1.6 || direction.Length > reach) return false;
            var stand = scent + direction.Normalized * .92;
            if (!StandingRoom(stand) || !ClearScenePath(owner.Position, stand) ||
                !ClearScenePath(dog.Position, stand) || NearbyResidents(stand, 2).Any(n =>
                    n != owner && n.Position.Distance(stand) < .75)) return false;
            dog.Scent = scent;
            dog.Stand = stand;
            dog.Age = 0;
            scentCooldown = 45 + (++scentStops * 31 % 46);
            return true;
        }
    }

    private static void TurnPepper(Companion dog, double yaw)
    {
        var turn = Math.IEEERemainder(yaw - dog.Yaw, Math.Tau);
        dog.Yaw += Math.Clamp(turn, -5 * FixedStep, 5 * FixedStep);
    }

    private static void MovePepper(Companion dog, Point target, double speed)
    {
        var delta = target - dog.Position;
        var step = Math.Min(delta.Length, speed * FixedStep);
        TurnPepper(dog, Math.Atan2(delta.X, delta.Z));
        dog.Position += delta.Normalized * step;
        dog.Distance += step;
        dog.Action = speed > 1.45 ? "trot" : "walk";
    }
}
