# Scheduled

`IsometricTownSimulation.Events.Scheduled`

[SaturdayProgram](SaturdayProgram.cs) lists the 16 Saturday scenes and tracks their time windows. [ScheduledEvents](ScheduledEvents.cs) keeps one set of handlers per town.

## Main classes

- [FirstEdition](FirstEdition.cs), [ShopHours](ShopHours.cs) and [Deliveries](Deliveries.cs) — Newspaper production, shop openings and closings, and three supply runs.
- [School](School.cs) and [Recess](Recess.cs) — Morning walks, playground visits and dismissal.
- [VictoryGarden](VictoryGarden.cs) and [Meals](Meals.cs) — Gardening, lunch and dinner.
- [DanceClass](DanceClass.cs), [Band](Band.cs) and [BijouTheater](BijouTheater.cs) — Swing lessons, a concert and a film.
- [Nightlife](Nightlife.cs), [LastCall](LastCall.cs) and [Strays](Strays.cs) — Bar visits, closing time and nightly animal gatherings.
- [Mail](Mail.cs), [Train](Train.cs) and [Fountain](Fountain.cs) — Postal rounds, train arrivals every 120 seconds of elapsed simulation time and hourly water displays.
