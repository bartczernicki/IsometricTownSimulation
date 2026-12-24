using IsometricTownSimulation.Intelligence.Perception;

namespace IsometricTownSimulation.Intelligence;

public sealed partial class IntelligenceWorld
{
    internal Func<int, Approach?>? QueueApproach { get; init; }
    private readonly List<(int Id, Approach Road)> queuedCars = [];

    // Individual waits qualify before there are enough vehicles for a bulletin.
    internal bool HasLongTrafficWait(int id)
    {
        foreach (var queued in queuedCars)
            if (queued.Id == id) return true;
        return false;
    }

    // The physical host also checks the actual trip, lane and driver at the
    // wheel. Explicitly reported faults remain repairable even when parked.
    private bool HasDriver(VehicleSample car) => car.Active && !car.Parked &&
        observations.TryGetValue(car.OwnerId, out var driver) && driver.Active && driver.VehicleId == car.Id;

    // Standalone intelligence tests and hosts without a street graph still
    // supply headings. Project onto the nearest cardinal direction and keep
    // opposing traffic, perpendicular approaches and parallel lanes separate.
    private static Approach ObservedApproach(VehicleSample car)
    {
        var dx = Math.Sin(car.Yaw);
        var dz = Math.Cos(car.Yaw);
        return Math.Abs(dx) > Math.Abs(dz)
            ? new(dx > 0 ? 0 : 1, dx > 0 ? car.X : -car.X, car.Z, 8)
            : new(dz > 0 ? 2 : 3, dz > 0 ? car.Z : -car.Z, car.X, 8);
    }

    // A real queue has a middle car with a close follower and a leader on
    // the same directed lane. Nearby parked cars cannot complete the chain.
    private bool QueueCenter(int id)
    {
        foreach (var center in queuedCars)
        {
            if (center.Id != id) continue;
            bool ahead = false, behind = false;
            foreach (var other in queuedCars)
            {
                if (other.Road.Lane != center.Road.Lane || Math.Abs(other.Road.Across - center.Road.Across) > 1) continue;
                var gap = other.Road.Along - center.Road.Along;
                if (gap is >= 2 and <= 9) ahead = true;
                if (gap is >= -9 and <= -2) behind = true;
                if (ahead && behind) return true;
            }
        }
        return false;
    }

    private void UpdateTrafficQueue(double dt)
    {
        queuedCars.Clear();
        for (var id = 0; id < vehicleCapacity; id++)
        {
            if (!vehicleObservations.TryGetValue(id, out var car)) { stopped.Remove(id); continue; }
            if (!HasDriver(car) || car.Broken || Math.Abs(car.Speed) >= .2 ||
                (QueueApproach is null ? ObservedApproach(car) : QueueApproach(id)) is not { } lane)
            {
                stopped[id] = 0;
                continue;
            }
            var wait = stopped[id] = stopped.GetValueOrDefault(id) + dt;
            if (wait + 1e-8 >= lane.RequiredWait) queuedCars.Add((id, lane));
        }
        if (RefreshQueue() || queuedCars.Count < 3 || EventSummary.Active >= 16) return;
        // The first qualifying middle car in ID order anchors both the
        // bulletin and the live camera. Never jump to another road on a tap.
        foreach (var (id, _) in queuedCars)
            if (QueueCenter(id) && vehicleObservations.TryGetValue(id, out var car))
            {
                NotifyEvent("congestion", "Traffic is backing up along the street", car.X, car.Z, 35, id);
                break;
            }
    }

    private bool RefreshQueue()
    {
        var active = false;
        foreach (var e in events)
        {
            if (e.Resolved || e.Kind != "congestion") continue;
            if (e.TargetId is int id && QueueCenter(id)) active = true;
            else Resolve(e, "The traffic queue has cleared.");
        }
        return active;
    }

    // A population change or load can retire a trip even while the clock is
    // paused. Remove stale anchors before publishing the next zero-time frame.
    internal void RetireTraffic(Func<int, bool> onTrip, bool reset)
    {
        if (reset) stopped.Clear();
        else for (var id = 0; id < vehicleCapacity; id++)
            if (!onTrip(id)) stopped.Remove(id);
        for (var i = queuedCars.Count - 1; i >= 0; i--)
            if (reset || !onTrip(queuedCars[i].Id)) queuedCars.RemoveAt(i);
        RefreshQueue();
        foreach (var e in events)
            if (!e.Resolved && e.Kind is "breakdown" or "emergency" && e.TargetId is int id && !onTrip(id))
                Resolve(e, "The trip ended and the motor is off the road.");
    }
}
