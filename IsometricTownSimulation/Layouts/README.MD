# Layouts

`IsometricTownSimulation.Layouts`

The simulation and renderer share these coordinates so residents walk to the same doors, seats and paths that appear on screen.

## Main classes

- [TownLayout](TownLayout.cs) and [DistrictSite](DistrictSite.cs) — Define streets, building locations and facing directions.
- [SignalSite](SignalSite.cs) and [StopSignSite](StopSignSite.cs) — Locate traffic controls at junctions.
- [ParkingSite](ParkingSite.cs), [BikeRack](BikeRack.cs) and [LoadingStop](TownLayout.LoadingStop.cs) — Locate parking spaces, bike racks and delivery stops.
- [ActivitySlot](TownLayout.ActivitySlot.cs) and [Station](TownLayout.Station.cs) — Specify where residents stand or sit and which way they face.
- [GardenLayout](GardenLayout.cs) — Defines the garden path and bench positions.

## Related folders

- [Geometry](../Geometry/) — Checks paths and clearance around obstacles.
- [Transportation](../Transportation/) — Uses the street layout to route vehicles and manage parking.
