using System.Text.Json;
using System.Text.Json.Nodes;
using IsometricTownSimulation;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Snapshots;

internal static class TownSetupChecks
{
    internal static void Run()
    {
        var defaults = new TownSetupOptions();
        var legacy = JsonNode.Parse(defaults.ToJson())!.AsObject();
        legacy.Remove("baseRecall");
        legacy.Remove("travelVariation");
        IntelligenceChecks.Check(defaults is { BaseRecall: .8, TravelVariation: .2 } &&
            TownSetupOptions.FromJson(legacy.ToJsonString()) == defaults,
            "Older town settings load with the same recall and travel variation as a new town");
        var original = TownSetupPreview.Create(defaults, TownTrait.Extraversion);
        IntelligenceChecks.Check(original.Counts.SequenceEqual([49, 42, 52, 55, 42]) &&
            original.Percentages.SequenceEqual([13.4, 12.2, 40.1, 17.4, 16.9]), "Original seed and choices");
        var high = defaults with { Profile = defaults.Profile.With(TownTrait.Extraversion, DistributionShape.MostlyHigh) };
        var outgoing = TownSetupPreview.Create(high, TownTrait.Extraversion);
        IntelligenceChecks.Check(outgoing.Counts.SequenceEqual([25, 32, 29, 46, 108]) &&
            outgoing.Percentages.SequenceEqual([11.2, 10.1, 50.2, 14.5, 14.0]), "Outgoing preview");
        var tuned = TownSetupPreview.Create(high with { Sociability = 0, Randomness = 1 }, TownTrait.Extraversion);
        IntelligenceChecks.Check(tuned.Counts.SequenceEqual(outgoing.Counts) && tuned.Probabilities[2] < outgoing.Probabilities[2],
            "Choice settings affect activity odds without rerolling neighbors");
        var empty = TownSetupPreview.Create(defaults with { People = 0 }, TownTrait.Hunger);
        IntelligenceChecks.Check(empty.Counts.Sum() == 0 && empty.Mean == null && empty.Probabilities.Length == 0 &&
            empty.Percentages.Length == 0, "No averages or probabilities for an empty town");

        foreach (var trait in Enum.GetValues<TownTrait>())
        {
            var means = new Dictionary<DistributionShape, double>();
            foreach (var shape in Enum.GetValues<DistributionShape>())
            {
                var setup = defaults with { Profile = defaults.Profile.With(trait, shape), People = 300 };
                var preview = TownSetupPreview.Create(setup, trait);
                IntelligenceChecks.Check(setup.Profile[trait] == shape && preview.Counts.Sum() == 300 &&
                    Math.Abs(preview.Probabilities.Sum() - 1) < 1e-12 && Math.Abs(preview.Percentages.Sum() - 100) < 1e-10,
                    $"Normalized preview for {trait} and {shape}");
                means.Add(shape, preview.Mean!.Value);
            }
            IntelligenceChecks.Check(means[DistributionShape.MostlyLow] < means[DistributionShape.Centered] &&
                means[DistributionShape.Centered] < means[DistributionShape.MostlyHigh], $"Shape affects {trait}");
        }

        RandomSeed();
        new TownSetupOptions(Seed: 1, People: 0, Traffic: 0, BaseRecall: 0, TravelVariation: 0).Validate();
        new TownSetupOptions(Seed: 1_000_000, People: 300, Traffic: 80, BaseRecall: 1, TravelVariation: .5).Validate();
        foreach (var invalid in new[] { defaults with { Seed = 0 }, defaults with { Seed = 1_000_001 },
            defaults with { People = -1 }, defaults with { People = 301 },
            defaults with { Traffic = -1 }, defaults with { Traffic = 81 }, defaults with { Randomness = double.NaN },
            defaults with { BaseRecall = double.NaN }, defaults with { BaseRecall = -.01 }, defaults with { BaseRecall = 1.01 },
            defaults with { TravelVariation = double.NaN }, defaults with { TravelVariation = -.01 }, defaults with { TravelVariation = .51 },
            defaults with { Sociability = 2.1 }, defaults with { Profile = new() { Curiosity = (DistributionShape)42 } } })
        {
            try { invalid.Validate(); throw new Exception($"Accepted invalid setup {invalid}"); }
            catch (ArgumentOutOfRangeException) { }
        }
        EligibilitySettings();
        LaunchAndRestore(defaults, high);
    }

    private static void EligibilitySettings()
    {
        var world = new IntelligenceWorld(capacity: 1, vehicleCapacity: 0);
        world.Configure("baseRecall", .45);
        world.Configure("travelVariation", .35);
        var saved = world.ExportMemory();
        var restored = new IntelligenceWorld(capacity: 1, vehicleCapacity: 0);
        restored.ImportMemory(saved);
        var snapshot = JsonNode.Parse(restored.ExportMemory())!.AsObject();
        IntelligenceChecks.Check(snapshot["baseRecall"]!.GetValue<double>() == .45 &&
            snapshot["travelVariation"]!.GetValue<double>() == .35, "Standalone memories retain both eligibility settings");
        snapshot.Remove("baseRecall");
        snapshot.Remove("travelVariation");
        restored.ImportMemory(snapshot.ToJsonString());
        IntelligenceChecks.Check(JsonSerializer.Deserialize(restored.ExportMemory(), IntelligenceJsonContext.Default.WorldMemory)
            is { BaseRecall: .8, TravelVariation: .2 }, "Older memories load the default eligibility settings");
        foreach (var (key, value) in new[] { ("baseRecall", 1.01), ("travelVariation", -.01) })
        {
            snapshot[key] = value;
            try { restored.ImportMemory(snapshot.ToJsonString()); throw new Exception($"Accepted invalid saved {key}"); }
            catch (InvalidDataException) { }
            snapshot.Remove(key);
        }
    }

    private static void RandomSeed()
    {
        const long sameMillisecond = 1_800_000_000_123;
        var draws = new Random(21);
        var comparison = new Random(21);
        int Next() => (int)((comparison.Next(1_000_000) + sameMillisecond) % 1_000_000) + 1;
        var previous = Next();
        for (var i = 0; i < 50; i++)
        {
            // The first call deliberately encounters the current seed on its first draw.
            var actual = TownSetupOptions.RandomSeed(previous, draws, sameMillisecond);
            IntelligenceChecks.Check(actual == Next() && actual != previous && actual is >= 1 and <= 1_000_000,
                "Same-millisecond rolls use fresh draws and skip the current seed");
            previous = actual;
        }
        var rolled = TownSetupPreview.Create(new(previous), TownTrait.Patience);
        var manual = TownSetupPreview.Create(new(int.Parse(previous.ToString())), TownTrait.Patience);
        IntelligenceChecks.Check(rolled.Counts.SequenceEqual(manual.Counts) && rolled.Probabilities.SequenceEqual(manual.Probabilities),
            "Entering a generated seed recreates its preview");
    }

    private static void LaunchAndRestore(TownSetupOptions defaults, TownSetupOptions high)
    {
        var quick = TownSimulation.CreateGame(defaults.Seed);
        var unchanged = TownSimulation.CreateGame(defaults);
        IntelligenceChecks.Check(SnapshotJson.Serialize(quick.Advance(0)) == SnapshotJson.Serialize(unchanged.Advance(0)) &&
            quick.ExportMemory() == unchanged.ExportMemory(), "Untouched setup matches the default first frame");

        var custom = high with { People = 123, Traffic = 37, Randomness = .75, Sociability = 1.6,
            BaseRecall = .65, TravelVariation = .4,
            Profile = high.Profile.With(TownTrait.Hunger, DistributionShape.MostlyLow) };
        var wire = TownSetupOptions.FromJson(custom.ToJson());
        IntelligenceChecks.Check(wire == custom && wire.Profile.CustomCount == 2, "Worker setup round trip retains all distributions");
        var town = TownSimulation.CreateGame(wire);
        var selected = town.Brain.Residents.Take(custom.People).Select(r => r.Personality.Extraversion);
        IntelligenceChecks.Check(town.Population == 123 && town.Traffic == 37 &&
            selected.Average() == TownSetupPreview.Create(custom, TownTrait.Extraversion).Mean,
            "Launched population matches the preview");
        var start = JsonSerializer.Deserialize(town.ExportMemory(), IntelligenceJsonContext.Default.WorldMemory)!;
        var unchangedStart = JsonSerializer.Deserialize(quick.ExportMemory(), IntelligenceJsonContext.Default.WorldMemory)!;
        IntelligenceChecks.Check(start is { BaseRecall: .65, TravelVariation: .4 } &&
            unchangedStart is { BaseRecall: .8, TravelVariation: .2 }, "A new town uses its own eligibility controls");
        IntelligenceChecks.Check(start.Residents.Take(custom.People).Average(r => r.Needs.Hunger) ==
            TownSetupPreview.Create(custom, TownTrait.Hunger).Mean, "Starting needs match the preview");
        IntelligenceChecks.Check(start.Residents.Zip(unchangedStart.Residents).All(pair =>
            pair.First.Preferences.SequenceEqual(pair.Second.Preferences)),
            "Shaping a draw preserves unrelated activity tastes");

        town.Advance(.2);
        var resumed = TownSimulation.CreateGame(wire);
        resumed.ImportMemory(town.ExportMemory());
        var saved = JsonSerializer.Deserialize(resumed.ExportMemory(), IntelligenceJsonContext.Default.WorldMemory)!;
        IntelligenceChecks.Check(resumed.Brain.Residents.Select(r => r.Personality).SequenceEqual(town.Brain.Residents.Select(r => r.Personality)) &&
            saved.Randomness == custom.Randomness && saved.Sociability == custom.Sociability &&
            saved.BaseRecall == custom.BaseRecall && saved.TravelVariation == custom.TravelVariation &&
            saved.Elapsed == town.Brain.Elapsed && saved.Elapsed > 0, "Restore keeps the profile and elapsed time");
        resumed.Configure("baseRecall", 1);
        resumed.Configure("travelVariation", 0);
        resumed.ImportMemory(town.ExportMemory());
        IntelligenceChecks.Check(JsonSerializer.Deserialize(resumed.ExportMemory(), IntelligenceJsonContext.Default.WorldMemory)
            is { BaseRecall: 1, TravelVariation: 0, Randomness: .75 },
            "Active eligibility controls survive a memory load independently of behavioral randomness");
    }
}
