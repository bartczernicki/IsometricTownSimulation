# Venues

`IsometricTownSimulation.Venues`

This folder manages visits to indoor destinations. It connects the entrance on the town map to the seat, counter, or workstation a resident uses inside.

## Main classes

- [Venue](Venue.cs) — Defines visiting hours, stations, and interior routes.
- [VenueVisits](VenueVisits.cs) — Books visits and coordinates arrivals, seating, closing time, and departures.
- [Visit](Visit.cs) — Tracks one resident’s progress through a visit.
- [Interiors](Interiors.cs) — Calculates the resident’s visible position inside a building.
- [PlaceHours](PlaceHours.cs) — Reports opening hours, current status, and visitor count.

## Related folders

- [Scheduled events](../Events/Scheduled/) — Activities at the bar, dance studio, and newspaper office.
