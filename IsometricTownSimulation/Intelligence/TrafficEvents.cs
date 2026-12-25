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

    /// <summary>
    /// Projects a vehicle’s heading onto the nearest cardinal direction when the host has no street graph.
    /// This keeps opposing traffic and parallel lanes separate during queue detection.
    /// </summary>
    /// <param name="car">Observed vehicle pose used to estimate the directed lane.</param>
    /// <returns>The approach direction, longitudinal and lateral coordinates, and required wait in seconds.</returns>
    private static Approach ObservedApproach(VehicleSample car)
    {
        var dx = Math.Sin(car.Yaw);
        var dz = Math.Cos(car.Yaw);
        return Math.Abs(dx) > Math.Abs(dz)
            ? new(dx > 0 ? 0 : 1, dx > 0 ? car.X : -car.X, car.Z, 8)
            : new(dz > 0 ? 2 : 3, dz > 0 ? car.Z : -car.Z, car.X, 8);
    }

    /// <summary>
    /// Checks whether a stopped vehicle has a nearby leader and follower waiting on the same
    /// directed lane. Parked vehicles cannot complete the chain.
    /// </summary>
    /// <param name="id">Vehicle ID to test as a congestion anchor.</param>
    /// <returns>True if the vehicle is the middle of a qualifying queue.</returns>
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

    /// <summary>
    /// Accumulates stopped time for driven vehicles and announces a qualifying queue when no existing
    /// congestion report remains valid.
    /// </summary>
    /// <param name="dt">Simulation seconds to add to each uninterrupted wait.</param>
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

    /// <summary>
    /// Resolves congestion reports whose anchor vehicle no longer has waiting traffic on both sides.
    /// </summary>
    /// <returns>True if at least one reported queue still exists.</returns>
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

    /// <summary>
    /// Removes obsolete waits and resolves incidents for vehicles that left the road during a
    /// population change or load, even when the simulation is paused.
    /// </summary>
    /// <param name="onTrip">Predicate reporting whether the vehicle with a given ID still has an active trip.</param>
    /// <param name="reset">Whether to clear all wait timers and queue anchors, including those of ongoing trips.</param>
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
