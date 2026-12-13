using System.Text.Json;
using System.Text.Json.Serialization;

namespace Americana.Simulation;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(TownSimulation.Snapshot))]
internal partial class SnapshotJsonContext : JsonSerializerContext;

internal static class SnapshotJson
{
    public static string Serialize(TownSimulation.Snapshot snapshot) =>
        JsonSerializer.Serialize(snapshot, SnapshotJsonContext.Default.Snapshot);
}
