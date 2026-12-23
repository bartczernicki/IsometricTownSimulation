# Recorded decision journeys

[Mary Harris](MaryHarris.json) and [Arthur Clark](ArthurClark.json) contain real
decisions from seed 1946, captured at commit `a6270a7`. Each file preserves three
linked records in the inspector’s newest-first order, including the original
draws, scores, triggers and outcomes.

The town opened at 6 AM with 240 residents, 60 vehicles and the default
settings. The clock ran continuously at 4× speed for 400 simulation seconds.
The recorded times are elapsed simulation seconds. A clock adjustment in
another run could put the same elapsed time at a different time of day.

To reproduce the files, run this code inside the native `TownChecks` project
from the repository root. Start with a fresh game and advance it directly.

```csharp
using System.Text.Json;
using IsometricTownSimulation;

const int seed = 1946;
var town = TownSimulation.CreateGame(seed);
town.Configure("speed", 4);
for (var i = 0; i < 400; i++) town.Advance(.25);

Capture(17, 1149, 1214, 1294);
Capture(168, 326, 454, 521);

void Capture(int residentId, params long[] ids)
{
    var report = town.Brain.Inspect(residentId);
    var name = report.Name;
    var history = report.DecisionHistory!.Where(d => ids.Contains(d.DecisionId)).ToArray();
    var json = JsonSerializer.Serialize(new { seed, residentId, name, history },
        new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true });
    File.WriteAllText($"Tests/Fixtures/{name.Replace(" ", "")}.json", json);
}
```

Mary completed her playground visit in #1294. Her next decision, #1537,
started a separate visit to Victory Rose Garden at 388.0 seconds and has no
replacement link to #1294. The fixture therefore ends at the playground.
Arthur’s #521 records the visible-food rule that interrupted his trip to the
newsstand when his hunger reached 68.35%, above the 68% threshold.
