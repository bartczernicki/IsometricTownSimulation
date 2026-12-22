# Employment

`IsometricTownSimulation.Employment`

This folder defines who works where and when. Staff can arrive before a shop opens, stay after closing, or work a shift that crosses midnight.

## Main classes

- [TownStaff](TownStaff.cs) — Maps regular staff members to their workplaces.
- [TownStaff.Shift](TownStaff.Shift.cs) — Records shift hours and when the resident should leave home.
- [Workdays](Workdays.cs) — Assigns duties and directs staff to their posts.

## Related folders

- [Commuting](../Transportation/Commuting/) — Travel between home and work.
- [Scheduled events](../Events/Scheduled/) — Shop hours, mail runs, and deliveries.
