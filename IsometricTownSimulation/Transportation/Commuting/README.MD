# Commuting

`IsometricTownSimulation.Transportation.Commuting`

A resident can walk to a parked car or bicycle, ride to work, and finish the
trip on foot. The return journey uses the same vehicle.

## Main classes

- [Commutes](Commutes.cs) — Plans departure times and coordinates walking, driving, and cycling.
- [Commute](Commute.cs) — Stores one resident’s shift, workplace, and parking assignments.
- [CommutePhase](CommutePhase.cs) — Identifies whether the resident is waiting, outbound, working, returning, or finished.

## Related folders

- [Housing](../../Housing/) — Home routines and the household’s commute.
- [Parking](../Parking/) — The spaces used at each end of the trip.
