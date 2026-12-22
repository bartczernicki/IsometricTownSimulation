# Animals

`IsometricTownSimulation.Animals`

Pepper walks with a resident, while stray cats and dogs gather in the wash yard at night. This folder holds Pepper’s behavior and the animation data for both groups.

## Main classes

- [Pepper](Pepper.cs) — Coordinates crossings, scent stops, and catching up with the owner.
- [DogCompanion](DogCompanion.cs) — Stores Pepper’s position, action, and scent target.
- [DogPose](DogPose.cs) and [StrayPose](StrayPose.cs) — Describe each animal’s current pose for the renderer.

## Related folders

- [Scheduled events](../Events/Scheduled/) — [Strays](../Events/Scheduled/Strays.cs) directs the nightly gathering.
