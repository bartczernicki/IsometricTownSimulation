using System.Text.Json;
using System.Text.Json.Serialization;
using Americana.Simulation.Intelligence;

namespace Americana.Simulation;

internal sealed record LifeWorkerMetrics(
    int AdvanceCalls, int HelperSteps, double AdvanceMilliseconds, double HelperMilliseconds,
    double SerializationMilliseconds, double SimulationMilliseconds, int FirstSnapshotBytes,
    int LastSnapshotBytes, long SnapshotBytes, int MaxUpdateBytes, int DebugUpdates);

// Prepare worker messages for .NET 12 Native AOT by generating their JSON contracts at build time.
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(double[]))]
[JsonSerializable(typeof(int[]))]
[JsonSerializable(typeof(LifeWorkerMetrics))]
[JsonSerializable(typeof(InspectorReport))]
[JsonSerializable(typeof(TownSimulation.SocietyIncident[]))]
[JsonSerializable(typeof(TownSimulation.MomentVisit))]
internal partial class WorkerJsonContext : JsonSerializerContext;
