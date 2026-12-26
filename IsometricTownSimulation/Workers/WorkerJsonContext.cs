using System.Text.Json;
using System.Text.Json.Serialization;
using IsometricTownSimulation.Events;
using IsometricTownSimulation.Intelligence;

namespace IsometricTownSimulation.Workers;

/// <summary>
/// Provides generated JSON metadata for worker messages, including crowding
/// requests, inspection reports, bulletin entries, and performance metrics.
/// </summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(double[]))]
[JsonSerializable(typeof(int[]))]
[JsonSerializable(typeof(LifeWorkerMetrics))]
[JsonSerializable(typeof(InspectorReport))]
[JsonSerializable(typeof(DecisionCoverage))]
[JsonSerializable(typeof(Intelligence.DecisionMaking.EligibilityTrace))]
[JsonSerializable(typeof(SocietyIncident[]))]
[JsonSerializable(typeof(MomentVisit))]
internal partial class WorkerJsonContext : JsonSerializerContext;
