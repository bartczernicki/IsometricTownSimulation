using System.Text.Json;
using IsometricTownSimulation;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Snapshots;

internal static class TownSetupChecks
{
    internal static void Run()
    {
        var defaults = new TownSetupOptions();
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
        new TownSetupOptions(Seed: 1, People: 0, Traffic: 0).Validate();
        new TownSetupOptions(Seed: 1_000_000, People: 300, Traffic: 80).Validate();
        foreach (var invalid in new[] { defaults with { Seed = 0 }, defaults with { Seed = 1_000_001 },
            defaults with { People = -1 }, defaults with { People = 301 },
            defaults with { Traffic = -1 }, defaults with { Traffic = 81 }, defaults with { Randomness = double.NaN },
            defaults with { Sociability = 2.1 }, defaults with { Profile = new() { Curiosity = (DistributionShape)42 } } })
        {
            try { invalid.Validate(); throw new Exception($"Accepted invalid setup {invalid}"); }
            catch (ArgumentOutOfRangeException) { }
        }
        LaunchAndRestore(defaults, high);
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
            saved.Elapsed == town.Brain.Elapsed && saved.Elapsed > 0, "Restore keeps the profile and elapsed time");
    }
}
