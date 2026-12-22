# Perception

`IsometricTownSimulation.Intelligence.Perception`

[Society](../../Residents/Society.cs) captures positions before movement so residents make decisions from the same view of the town.

- [AgentSample](AgentSample.cs) and [VehicleSample](VehicleSample.cs) carry the physical state of each resident and vehicle for one step.
- [ObservationIndex](ObservationIndex.cs) looks up samples by ID and preserves the order in which IDs first appeared.
- [SpatialHash](SpatialHash.cs) groups outdoor pedestrians into cells for nearby searches and crowd counts.
