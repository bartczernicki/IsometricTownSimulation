using System.Text.Json;

namespace IsometricTownSimulation.Snapshots;

/// <summary>
/// Serializes a complete town snapshot in the JSON format shared by the renderer
/// and deterministic replay checks.
/// </summary>
internal static class SnapshotJson
{
    /// <summary>Encodes the complete frame using the renderer’s source-generated JSON contract.</summary>
    /// <param name="snapshot">Town state captured for a single frame.</param>
    /// <returns>The full snapshot JSON used to initialize a stream or compare replays.</returns>
    public static string Serialize(Snapshot snapshot) =>
        JsonSerializer.Serialize(snapshot, SnapshotJsonContext.Default.Snapshot);
}
