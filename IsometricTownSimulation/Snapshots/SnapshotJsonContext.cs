using System.Text.Json;
using System.Text.Json.Serialization;

namespace IsometricTownSimulation.Snapshots;

/// <summary>
/// Generates JSON metadata for the full town snapshot and the individual values
/// written into compact renderer updates.
/// </summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(Snapshot))]
internal partial class SnapshotJsonContext : JsonSerializerContext;
