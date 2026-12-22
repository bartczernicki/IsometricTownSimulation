using System.Text.Json;
using System.Text.RegularExpressions;

if (args.Length != 2)
    throw new ArgumentException("Usage: PreparePages <publish-directory> <Pages-base-path>");

var publish = args[0];
var basePath = args[1].TrimEnd('/') + "/";
if (!Regex.IsMatch(basePath, @"\A/(?:[A-Za-z0-9._-]+/)*\z") ||
    basePath.Split('/').Any(segment => segment is "." or ".."))
    throw new ArgumentException($"Invalid Pages base path: {args[1]}");

const string runtimeRoute = "_framework/dotnet.js";
var site = Path.Combine(publish, "wwwroot");
using var manifest = JsonDocument.Parse(File.ReadAllBytes(
    Path.Combine(publish, "IsometricTownSimulation.staticwebassets.endpoints.json")));

// The development server resolves this route itself. Static hosting needs a real file
// next to the fingerprinted runtime so its relative imports still resolve.
var runtimeAsset = manifest.RootElement.GetProperty("Endpoints").EnumerateArray()
    .Where(endpoint => endpoint.GetProperty("Route").GetString() == runtimeRoute &&
        endpoint.GetProperty("Selectors").GetArrayLength() == 0)
    .Select(endpoint => endpoint.GetProperty("AssetFile").GetString())
    .Single() ?? throw new InvalidDataException("The worker runtime endpoint has no asset file.");
if (!Regex.IsMatch(runtimeAsset, @"\A_framework/dotnet(?:\.[A-Za-z0-9_-]+)?\.js\z"))
    throw new InvalidDataException($"Unexpected uncompressed worker runtime asset: {runtimeAsset}");

var indexPath = Path.Combine(site, "index.html");
var index = File.ReadAllText(indexPath);
const string localBase = """<base href="/" />""";
var position = index.IndexOf(localBase, StringComparison.Ordinal);
if (position < 0 || position != index.LastIndexOf(localBase, StringComparison.Ordinal))
    throw new InvalidDataException("Expected exactly one root base tag in published index.html.");

if (runtimeAsset != runtimeRoute)
    File.Copy(Path.Combine(site, runtimeAsset), Path.Combine(site, runtimeRoute), overwrite: true);
File.WriteAllText(indexPath, index.Replace(localBase, $"""<base href="{basePath}" />""", StringComparison.Ordinal));
Console.WriteLine($"Prepared Pages site at {basePath} with worker runtime from {runtimeAsset}.");
