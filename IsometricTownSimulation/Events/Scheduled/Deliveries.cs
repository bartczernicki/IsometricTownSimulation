using IsometricTownSimulation.Employment;
using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Intelligence;
using static IsometricTownSimulation.TownSimulation;

namespace IsometricTownSimulation.Events.Scheduled;

/// <summary>
/// Schedules supply trucks for the market, diner and tavern around their owners’ shifts.
/// Drivers wait at the curb, carry each crate to the door and leave after the handoff.
/// The first morning’s trucks arrive at opening time instead of before the shops open.
/// </summary>
internal sealed class Deliveries(TownSimulation town, int seed)
{
    private readonly Drop[] drops =
    [
        new(TownStaff.Market, "produce", 11, "fresh fruit and vegetables"),
        new(TownStaff.Diner, "provisions", 6, "milk, bread and eggs"),
        new(TownStaff.Publican, "liquor", 14, "bottles of liquor")
    ];

    private readonly SeededRandom supplyRandom = new(SeededRandom.Derive(seed, 611_000));

    internal IReadOnlyList<Drop> Drops => drops;
    internal Drop Find(string site) => drops.First(d => d.Site == site);

    internal void Reset()
    {
        foreach (var drop in drops)
        {
            town.Program.Remove(drop.Kind);
            town.Program.CloseWindow(drop.Kind);
            drop.Reception = 0;
        }
    }

    internal string DeliveryDetail(string kind)
    {
        var drop = drops.First(d => d.Kind == kind);
        return $"Unloading {drop.Goods} for {town.Resident(drop.Owner).Name} · " +
            $"{drop.Total - drop.Cargo} of {drop.Total} {(drop.Total == 1 ? "crate" : "crates")} received";
    }

    internal string? ReceivingSupplies(int id)
    {
        foreach (var drop in drops)
            if (id == drop.Owner && drop.Reception > 0)
                return drop.Cargo > 0 ? $"Receiving {drop.Goods} at the door." : $"Putting away the {drop.Goods}.";
        return null;
    }

    /// <summary>
    /// Dispatches each supplier once per delivery window and advances unloading one step.
    /// The driver waits for the owner, hands over each crate and leaves when finished
    /// or when the owner can no longer receive the shipment.
    /// </summary>
    internal void Update()
    {
        if (town.Traffic == 0) return;
        var h = town.ClockHour;
        foreach (var d in drops)
        {
            var prep = d.Shift.Start;
            // A fresh town starts at opening time. Let the two morning
            // suppliers drive in through the tunnel while the owners are
            // already at work. Later mornings keep the pre-opening runs.
            var openingRun = town.Homes.OpeningMorning && d.Owner is TownStaff.Market or TownStaff.Diner;
            var deadline = openingRun ? StartHour + 1 : prep + 1;
            var scheduled = h >= (openingRun ? StartHour : town.DayCycle ? d.DispatchAt : prep) && h < deadline;
            var truck = town.Visitors.DeliveryTruck(d.Site);
            if (truck == null)
            {
                if (!scheduled)
                {
                    town.Program.CloseWindow(d.Kind);
                    town.Program.Remove(d.Kind);
                    continue;
                }
                if (d.Owner >= town.Population || town.Program.HasWindow(d.Kind) ||
                    !town.Visitors.TrySendDelivery(d.Site)) continue;
                town.Program.OpenWindow(d.Kind);
                d.Cargo = d.Total = 1 + (int)(supplyRandom.Next() * 4);
                d.Reception = d.Phase = 0;
                var shop = town.Brain.Site(d.Site);
                d.Door = new(shop.X, shop.Z);
                d.Start(DropStage.Inbound, town.Elapsed);
                continue;
            }
            if (d.Stage == DropStage.Outbound || !town.Visitors.DeliveryAtCurb(d.Site)) continue;
            // A skipped shift, a missing owner or a delayed journey cannot hold the lane indefinitely.
            var ownerReady = d.Owner < town.Population && town.Schedule.Duties.TryGetValue(d.Owner, out var job) &&
                job.Site == d.Site && job.Arrived >= 0 && town.Resident(d.Owner).VisitStage == "inside";
            if (!ownerReady && (d.Stage != DropStage.Inbound || town.Elapsed - d.Since > 55 || h >= deadline))
            {
                town.Program.Remove(d.Kind);
                d.Reception = 0;
                if (town.Visitors.SendDeliveryAway(d.Site)) d.Start(DropStage.Outbound, town.Elapsed);
                continue;
            }
            if (!ownerReady) continue;
            var cab = truck.Position + new Point(-.21, -1.68);
            var bed = truck.Position + new Point(2.24, -1.68);
            var doorstep = d.Door + new Point(0, 1.02);
            if (d.Stage == DropStage.Inbound)
            {
                d.Position = cab;
                d.Yaw = Math.PI;
                d.Start(DropStage.Exit, town.Elapsed);
                town.Program.StartDelivery(d.Kind, new(d.Door.X, (truck.Position.Z + d.Door.Z) / 2));
            }
            truck.Status = $"Unloading {d.Goods}";
            d.Reception = Math.Clamp(d.Reception + (d.Cargo > 0 ? 1 : -1) * FixedStep / 3.8, 0, 1);
            switch (d.Stage)
            {
                case DropStage.Exit: Timed(.85, DropStage.ToBed); break;
                case DropStage.ToBed: Walk(bed, DropStage.Lift, 1.5); break;
                case DropStage.Lift:
                    d.Yaw = 0;
                    Timed(1.35, DropStage.Carry);
                    break;
                case DropStage.Carry: Walk(doorstep, DropStage.Handoff, 1.03); break;
                case DropStage.Handoff:
                    d.Yaw = Math.PI;
                    if (Timed(1.6, DropStage.Back))
                    {
                        d.Cargo--;
                        if (d.Cargo == 0)
                        {
                            var amount = d.Total == 1 ? "1 crate" : $"{d.Total} crates";
                            town.Brain.RecallSaturday(d.Owner, $"Received {amount} of {d.Goods}.", new());
                            town.Program.FinishDelivery(d.Kind, amount);
                        }
                    }
                    break;
                case DropStage.Back: Walk(bed, d.Cargo > 0 ? DropStage.Lift : DropStage.ToCab, 1.45); break;
                case DropStage.ToCab: Walk(cab, DropStage.Board, 1.5); break;
                case DropStage.Board:
                    d.Yaw = 0;
                    d.Progress = Math.Min(1, (town.Elapsed - d.Since) / .85);
                    if (d.Progress == 1 && d.Reception == 0 && town.Visitors.SendDeliveryAway(d.Site))
                        d.Start(DropStage.Outbound, town.Elapsed);
                    break;
            }

            bool Timed(double duration, DropStage next)
            {
                d.Progress = Math.Min(1, (town.Elapsed - d.Since) / duration);
                if (d.Progress < 1) return false;
                d.Start(next, town.Elapsed);
                return true;
            }
            void Walk(Point goal, DropStage next, double pace)
            {
                var offset = goal - d.Position;
                var distance = Math.Min(pace * FixedStep, offset.Length);
                var point = d.Position + offset.Normalized * distance;
                if (!town.SceneGeometry.WalkingPathClear(d.Position, point) || town.Society.VehicleBlocksStep(d.Position, point, truck)) return;
                d.Position = point;
                d.Yaw = Math.Atan2(offset.X, offset.Z);
                d.Phase += distance * 5;
                if (point.Distance(goal) < .001) d.Start(next, town.Elapsed);
            }
        }
    }
}
