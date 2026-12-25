using System.Text.Json.Serialization;

namespace IsometricTownSimulation.Intelligence;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(WorldMemory))]
[JsonSerializable(typeof(TownSetupOptions))]
internal partial class IntelligenceJsonContext : JsonSerializerContext;
