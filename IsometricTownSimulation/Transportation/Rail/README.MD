# Rail

`IsometricTownSimulation.Transportation.Rail`

The train follows elapsed simulation time. Changing the town clock leaves
the train where it is in its journey.

## Main classes

- [TrainSchedule](TrainSchedule.cs) — Exposes the train’s motion and progress through its platform stop.
- [TrainSchedule.Pose](TrainSchedule.Pose.cs) — Captures position, velocity, visibility, and the current [phase](TrainSchedule.Phase.cs).
- [TrainPose](TrainPose.cs) — Carries those values to the renderer with the phase expressed as text.

## Related folders

- [Scheduled events](../../Events/Scheduled/) — [Train](../../Events/Scheduled/Train.cs) defines the arrival, stop, and departure timings.
