# Activities

`IsometricTownSimulation.Activities`

An appointment gives one resident a destination and a task. This folder handles how residents reach their activities and what they do when they arrive.

## Main classes

- [DailySchedule](DailySchedule.cs) — Assigns and updates each resident’s [Appointment](Appointment.cs) as conditions change.
- [ActivityLocations](ActivityLocations.cs) — Connects activity sites to footpaths, including the direct paths from station benches to the platform, and supplies [ActivityPose](ActivityPose.cs) data for animation.
- [NightWalks](NightWalks.cs) — Guides patrons home from Ott’s Bar. [NightWalk](NightWalk.cs) tracks one trip and [NightStop](NightStop.cs) identifies the next stop.

## Related folders

- [Scheduled events](../Events/Scheduled/) — Town activities that recruit participants at specific times.
