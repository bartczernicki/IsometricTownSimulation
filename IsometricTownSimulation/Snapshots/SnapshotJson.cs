using System.Text.Json;

namespace IsometricTownSimulation.Snapshots;

/// <summary>
/// Serializes a complete town snapshot in the JSON format shared by the renderer
/// and deterministic replay checks.
/// </summary>
internal static class SnapshotJson
{
    public static string Serialize(Snapshot snapshot) =>
        JsonSerializer.Serialize(snapshot, SnapshotJsonContext.Default.Snapshot);
}
