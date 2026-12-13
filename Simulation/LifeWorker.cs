using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Diagnostics;
using Americana.Simulation;
using Americana.Simulation.Intelligence;

namespace Americana;

[SupportedOSPlatform("browser")]
public static partial class LifeWorker
{
    private static TownSimulation? simulation;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static double helperMilliseconds, advanceMilliseconds, serializationMilliseconds;
    private static int helperSteps, advanceCalls;

    [JSExport]
    public static string Initialize(int seed)
    {
        simulation = new TownSimulation(seed, true);
        helperMilliseconds = advanceMilliseconds = serializationMilliseconds = 0;
        helperSteps = advanceCalls = 0;
        return SnapshotJson.Serialize(simulation.Advance(0));
    }

    [JSExport]
    public static async Task<string> Advance(double seconds)
    {
        var start = Stopwatch.GetTimestamp();
        // An empty helper response requests the owner's spatial-query fallback for this fixed step.
        var result = await Current.AdvanceParallel(seconds, async people =>
        {
            var helperStart = Stopwatch.GetTimestamp();
            var response = await CalculateCrowding(Serialize(Crowding.Pack(people)), people.Length);
            helperMilliseconds += Stopwatch.GetElapsedTime(helperStart).TotalMilliseconds;
            helperSteps++;
            return response.Length == 0 ? null : JsonSerializer.Deserialize<int[]>(response, Json)
                ?? throw new InvalidOperationException("Life worker returned invalid crowding data.");
        });
        advanceMilliseconds += Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        advanceCalls++;
        var serializeStart = Stopwatch.GetTimestamp();
        var json = SnapshotJson.Serialize(result);
        serializationMilliseconds += Stopwatch.GetElapsedTime(serializeStart).TotalMilliseconds;
        return json;
    }

    [JSExport]
    public static string Metrics() => Serialize(new
    {
        advanceCalls, helperSteps, advanceMilliseconds, helperMilliseconds, serializationMilliseconds,
        simulationMilliseconds = advanceMilliseconds - helperMilliseconds
    });

    [JSImport("calculateCrowding", "life-crowding")]
    private static partial Task<string> CalculateCrowding(string agents, int count);

    [JSExport]
    public static string Crowds(string agents, int start, int end)
    {
        var observations = JsonSerializer.Deserialize<double[]>(agents, Json)
            ?? throw new ArgumentException("Crowding observations are missing.");
        return Serialize(Crowding.Calculate(observations, start, end));
    }

    [JSExport]
    public static string Inspect(string id) => Serialize(Current.Inspect(id));

    [JSExport]
    public static string Incidents() => Serialize(Current.GetIncidents());

    [JSExport]
    public static string ExportMemory() => Current.ExportMemory();

    [JSExport]
    public static void ImportMemory(string json) => Current.ImportMemory(json);

    [JSExport]
    public static void Focus(double x, double z) => Current.SetFocus(x, z);

    [JSExport]
    public static bool Barrier() => true;

    private sealed record PoseInput(int Id, double Phase, bool Walking, string Role, string State);
    private sealed record PoseResult(int Id, double Phase, double Leg0, double Leg1, double Arm0, double Arm1,
        double TorsoY, double HeadY, double HeadZ);

    [JSExport]
    public static string Poses(string json)
    {
        var inputs = JsonSerializer.Deserialize<PoseInput[]>(json, Json) ?? throw new ArgumentException("Pose batch is missing.");
        return Serialize(inputs.Select(p =>
        {
            var cycle = p.Phase * (p.Role == "chase" ? 8 : 5.5);
            double Leg(int k) => p.Walking ? Math.Sin(cycle + k * Math.PI) * .5 :
                p.State == "hopscotch" ? Math.Sin(p.Phase * 3 + k) * .55 : Math.Sin(p.Phase * .6 + k) * .015;
            double Arm(int k) => p.Walking ? -Math.Sin(cycle + k * Math.PI) * .4 : -.08 + Math.Sin(p.Phase * .7 + k) * .06;
            return new PoseResult(p.Id, p.Phase, Leg(0), Leg(1), Arm(0), Arm(1),
                .88 + (p.Walking ? Math.Abs(Math.Sin(cycle)) * .035 : Math.Sin(p.Phase * 1.5) * .008),
                Math.Sin(p.Phase * .6) * .16, Math.Sin(p.Phase * .4) * .025);
        }).ToArray());
    }

    [JSExport]
    public static void Configure(string key, string json)
    {
        using var document = JsonDocument.Parse(json);
        var element = document.RootElement;
        object value = element.ValueKind switch
        {
            JsonValueKind.String => element.GetString()!,
            JsonValueKind.Number => element.GetDouble(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw new ArgumentException("Unsupported configuration value.")
        };
        Current.Configure(key, value);
    }

    private static TownSimulation Current => simulation ?? throw new InvalidOperationException("Life worker is not initialized.");
    private static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Json);
}
