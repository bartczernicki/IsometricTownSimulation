using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Layouts;
using IsometricTownSimulation.Residents;
using IsometricTownSimulation.Transportation.Roads;
using static IsometricTownSimulation.TownSimulation;

namespace IsometricTownSimulation.Animals;

/// <summary>
/// Keeps Pepper close to the owner while allowing scent stops, changes of pace, and safe crossings.
/// </summary>
internal sealed class Pepper(TownSimulation town)
{
    internal const int DogOwner = 10;
    private const double SniffSeconds = 1.8, TurnSeconds = .35, MarkSeconds = 1.65;

    private DogCompanion? pepper;
    private double scentCooldown;
    private int scentStops;

    internal DogCompanion? Companion => pepper;
    internal double ScentCooldown => scentCooldown;

    internal void Reset()
    {
        pepper = null;
        scentCooldown = 0;
        scentStops = 0;
    }

    /// <summary>Computes the dog’s animation progress from the current scent-stop phase.</summary>
    /// <returns>The visible dog pose, or <see langword="null"/> if Pepper or the owner is absent.</returns>
    internal DogPose? PepperPose()
    {
        if (pepper is not { } dog || DogOwner >= town.Population) return null;
        var progress = dog.Action switch
        {
            "sniff" => dog.Age / SniffSeconds,
            "mark" => (dog.Age - SniffSeconds - TurnSeconds) / MarkSeconds,
            _ => 0
        };
        return new(dog.Position.X, dog.Position.Z, dog.Yaw, dog.Action, progress, dog.Distance);
    }

    /// <summary>
    /// Stops the owner and turns them toward Pepper during a scent stop when no crossing,
    /// active duty, or vehicle detour takes priority.
    /// </summary>
    /// <param name="n">Pedestrian being considered for a pause.</param>
    /// <returns>True if waiting for Pepper consumes this movement step.</returns>
    internal bool HoldForPepper(Resident n)
    {
        if (n.Id != DogOwner || pepper is not { Scent: not null } dog || n.Crossing ||
            n.WaitingCrossing >= 0 || n.CourtesyPoint.HasValue || town.Schedule.HasDuty(n.Id)) return false;
        var look = dog.Position - n.Position;
        n.Yaw = Math.Atan2(look.X, look.Z);
        n.Walking = false;
        n.State = "Waiting for Pepper";
        return true;
    }

    /// <summary>
    /// Updates Pepper after the owner moves. Keeps the pair together at crossings, checks room
    /// for scent stops, and removes Pepper when the owner leaves the outdoor walk.
    /// </summary>
    internal void Step()
    {
        var owner = town.Residents[DogOwner];
        if (DogOwner >= town.Population || owner.VehicleId.HasValue || owner.VisitStage.Length > 0 ||
            town.GetActivity(DogOwner) != null)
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
            if (town.SceneGeometry.ClearScenePath(owner.Position, beside)) pepper.Position = beside;
        }
        var dog = pepper;
        var crossing = owner.Crossing || owner.WaitingCrossing >= 0 || owner.ReturningToCurb;
        if (owner.Walking) scentCooldown -= FixedStep;
        if (crossing || owner.CourtesyPoint.HasValue || town.Schedule.HasDuty(owner.Id) || town.Courtesy.OnRoad(owner.Position))
            dog.Scent = null;
        else if (dog.Scent == null && scentCooldown <= 0 && owner.Walking)
            FindScent(dog, owner);

        if (dog.Scent is { } scent)
        {
            if (!WalkDetours.WalkingBodyClear(dog.Position, dog.Stand, town.Society.NearbyCars(dog.Position, 9), .24))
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
        var lead = crossing ? 0 : owner.Walking ? .83 * Math.Sin(town.Elapsed * 1.13) - .15 : -.34;
        var target = owner.Position + forward * lead + side * (crossing ? .48 : .65);
        if (!crossing && !town.SceneGeometry.ClearScenePath(owner.Position, target))
        {
            target = owner.Position + forward * lead - side * .56;
            if (!town.SceneGeometry.ClearScenePath(owner.Position, target)) target = owner.Position;
        }
        if (!WalkDetours.WalkingBodyClear(dog.Position, target, town.Society.NearbyCars(owner.Position, 8), .22)) target = owner.Position;
        var gap = dog.Position.Distance(target);
        if (gap > .035) MovePepper(dog, target, Math.Clamp(4 * gap, .45, 2.85));
        else
        {
            dog.Action = "idle";
            TurnPepper(dog, owner.Yaw);
        }
    }

    /// <summary>
    /// Chooses a reachable hydrant or tree with standing room and schedules the next search
    /// using only time spent walking.
    /// </summary>
    /// <param name="dog">Companion whose scent target, standing position, and action timer may change.</param>
    /// <param name="owner">Walker whose position limits the search distance.</param>
    private void FindScent(DogCompanion dog, Resident owner)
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
            if (!SceneGeometry.StandingRoom(stand) || !town.SceneGeometry.ClearScenePath(owner.Position, stand) ||
                !town.SceneGeometry.ClearScenePath(dog.Position, stand) || town.Society.NearbyResidents(stand, 2).Any(n =>
                    n != owner && n.Position.Distance(stand) < .75)) return false;
            dog.Scent = scent;
            dog.Stand = stand;
            dog.Age = 0;
            scentCooldown = 45 + (++scentStops * 31 % 46);
            return true;
        }
    }

    private static void TurnPepper(DogCompanion dog, double yaw)
    {
        var turn = Math.IEEERemainder(yaw - dog.Yaw, Math.Tau);
        dog.Yaw += Math.Clamp(turn, -5 * FixedStep, 5 * FixedStep);
    }

    /// <summary>
    /// Steps toward a target without overshooting and updates heading, stride distance, and gait.
    /// </summary>
    /// <param name="dog">Companion to move and animate.</param>
    /// <param name="target">Desired world position.</param>
    /// <param name="speed">Travel speed in world units per simulation second.</param>
    private static void MovePepper(DogCompanion dog, Point target, double speed)
    {
        var delta = target - dog.Position;
        var step = Math.Min(delta.Length, speed * FixedStep);
        TurnPepper(dog, Math.Atan2(delta.X, delta.Z));
        dog.Position += delta.Normalized * step;
        dog.Distance += step;
        dog.Action = speed > 1.45 ? "trot" : "walk";
    }
}
