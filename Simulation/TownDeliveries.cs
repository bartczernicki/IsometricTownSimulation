namespace Americana.Simulation;

public sealed partial class TownSimulation
{
    // Neither the truck nor the supplier belongs to a local household.
    public sealed record VisitorPose(int Id, string Kind, int Revision, double X, double Z, double Yaw,
        double Velocity, string Status, string? Site, int Cargo, SupplierPose? Driver, int TotalCargo = 0);
    public sealed record SupplierPose(int Owner, double X, double Z, double Yaw, string Action,
        double Progress, double Phase, double Reception, double DoorX, double DoorZ);

    private enum DropStage { Inbound, Exit, ToBed, Lift, Carry, Handoff, Back, ToCab, Board, Outbound }
    private sealed class Drop(int owner, string kind, double leadMinutes, string goods)
    {
        public readonly TownStaff.Shift Shift = TownStaff.Roster[owner];
        public readonly string Kind = kind, Goods = goods;
        public readonly double DispatchAt = TownStaff.Roster[owner].Start - leadMinutes * TownHoursPerSecond;
        public string Site => Shift.Site;
        public int Owner => Shift.Id;
        public DropStage Stage;
        public int Cargo, Total;
        public double Progress, Phase, Reception, Since;
        public Point Position, Door;
        public double Yaw;
        public void Start(DropStage stage, double now)
        {
            Stage = stage;
            Since = now;
            Progress = 0;
        }
    }

    private readonly Drop[] drops =
    [
        new(TownStaff.Market, "produce", 11, "fresh fruit and vegetables"),
        new(TownStaff.Diner, "provisions", 6, "milk, bread and eggs"),
        new(TownStaff.Publican, "liquor", 14, "bottles of liquor")
    ];

    private readonly Intelligence.SeededRandom supplyRandom;

    private void ResetOutsideTraffic()
    {
        ResetVisitors();
        foreach (var drop in drops)
        {
            performances.Remove(drop.Kind);
            windows.Remove(drop.Kind);
            drop.Reception = 0;
        }
    }

    private string DeliveryDetail(string kind)
    {
        var drop = drops.First(d => d.Kind == kind);
        return $"Unloading {drop.Goods} for {neighbors[drop.Owner].Name} · {drop.Total - drop.Cargo} of {drop.Total} {(drop.Total == 1 ? "crate" : "crates")} received";
    }

    private string? ReceivingSupplies(int id)
    {
        foreach (var drop in drops)
            if (id == drop.Owner && drop.Reception > 0)
                return drop.Cargo > 0 ? $"Receiving {drop.Goods} at the door." : $"Putting away the {drop.Goods}.";
        return null;
    }

    private VisitorPose[] VisitorSnapshot()
    {
        if (!visitors.Any(c => !c.Pending)) return [];
        return ActiveVisitors().Select(c =>
        {
            var site = DeliverySite(c.Id);
            var drop = site == null ? null : drops.First(d => d.Site == site);
            var driver = drop is { Stage: > DropStage.Inbound and < DropStage.Outbound }
                ? new SupplierPose(drop.Owner, drop.Position.X, drop.Position.Z, drop.Yaw, drop.Stage.ToString(),
                    drop.Progress, drop.Phase, drop.Reception, drop.Door.X, drop.Door.Z) : null;
            return new VisitorPose(c.Id, c.Kind, c.Revision, c.Position.X, c.Position.Z, c.Yaw, c.Velocity,
                c.Status, site, drop?.Cargo ?? 0, driver, drop?.Total ?? 0);
        }).ToArray();
    }

    private void UpdateDeliveries()
    {
        if (traffic == 0) return;
        var h = ClockHour;
        foreach (var d in drops)
        {
            var prep = d.Shift.Start;
            // A fresh town starts at opening time. Let the two morning
            // suppliers drive in through the tunnel while the owners are
            // already at work. Later mornings keep the pre-opening runs.
            var openingRun = openingMorning && d.Owner is TownStaff.Market or TownStaff.Diner;
            var deadline = openingRun ? StartHour + 1 : prep + 1;
            var scheduled = h >= (openingRun ? StartHour : dayCycle ? d.DispatchAt : prep) && h < deadline;
            var truck = DeliveryTruck(d.Site);
            if (truck == null)
            {
                if (!scheduled)
                {
                    windows.Remove(d.Kind);
                    performances.Remove(d.Kind);
                    continue;
                }
                if (d.Owner >= population || windows.Contains(d.Kind) || !TrySendDelivery(d.Site)) continue;
                windows.Add(d.Kind);
                d.Cargo = d.Total = 1 + (int)(supplyRandom.Next() * 4);
                d.Reception = d.Phase = 0;
                var shop = intelligence!.Site(d.Site);
                d.Door = new(shop.X, shop.Z);
                d.Start(DropStage.Inbound, elapsed);
                continue;
            }
            if (d.Stage == DropStage.Outbound || !DeliveryAtCurb(d.Site)) continue;
            // A skipped shift, a missing owner or a delayed journey cannot hold the lane indefinitely.
            var ownerReady = d.Owner < population && duties.TryGetValue(d.Owner, out var job) &&
                job.Site == d.Site && job.Arrived >= 0 && neighbors[d.Owner].VisitStage == "inside";
            if (!ownerReady && (d.Stage != DropStage.Inbound || elapsed - d.Since > 55 || h >= deadline))
            {
                performances.Remove(d.Kind);
                d.Reception = 0;
                if (SendDeliveryAway(d.Site)) d.Start(DropStage.Outbound, elapsed);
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
                d.Start(DropStage.Exit, elapsed);
                var show = Saturday.First(s => s.Kind == d.Kind);
                performances[d.Kind] = new($"event-day-{++occurrence}", d.Kind, null, false, "",
                    elapsed, double.MaxValue, show.Title, d.Door.X, (truck.Position.Z + d.Door.Z) / 2);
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
                            intelligence!.RecallSaturday(d.Owner, $"Received {amount} of {d.Goods}.", new());
                            var show = performances[d.Kind];
                            performances[d.Kind] = show with { Resolved = true, Expires = elapsed, Resolution = $"{amount} delivered." };
                        }
                    }
                    break;
                case DropStage.Back: Walk(bed, d.Cargo > 0 ? DropStage.Lift : DropStage.ToCab, 1.45); break;
                case DropStage.ToCab: Walk(cab, DropStage.Board, 1.5); break;
                case DropStage.Board:
                    d.Yaw = 0;
                    d.Progress = Math.Min(1, (elapsed - d.Since) / .85);
                    if (d.Progress == 1 && d.Reception == 0 && SendDeliveryAway(d.Site))
                        d.Start(DropStage.Outbound, elapsed);
                    break;
            }

            bool Timed(double duration, DropStage next)
            {
                d.Progress = Math.Min(1, (elapsed - d.Since) / duration);
                if (d.Progress < 1) return false;
                d.Start(next, elapsed);
                return true;
            }
            void Walk(Point goal, DropStage next, double pace)
            {
                var offset = goal - d.Position;
                var distance = Math.Min(pace * FixedStep, offset.Length);
                var point = d.Position + offset.Normalized * distance;
                if (VehicleBlocksStep(d.Position, point, truck)) return;
                d.Position = point;
                d.Yaw = Math.Atan2(offset.X, offset.Z);
                d.Phase += distance * 5;
                if (point.Distance(goal) < .001) d.Start(next, elapsed);
            }
        }
    }
}
