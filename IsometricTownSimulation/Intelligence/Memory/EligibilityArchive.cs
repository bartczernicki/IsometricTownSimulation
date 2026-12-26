using System.Text;
using IsometricTownSimulation.Intelligence.DecisionMaking;

namespace IsometricTownSimulation.Intelligence.Memory;

/// <summary>
/// Step 1 can include many more activities than the twelve retained scores. Store the labels
/// once per resident and the exact doubles for every decision, only when taking a snapshot.
/// </summary>
internal static class EligibilityArchive
{
    private const byte Version = 1;
    private const int OptionLimit = 200; // Same bound as the resident's discovered destinations.
    private static readonly Encoding Utf8 = new UTF8Encoding(false, true);

    internal static byte[]? Capture(ResidentMemory resident)
    {
        var count = resident.Memories.Count(m => m.Decision?.Evidence?.Eligibility is not null) +
            (resident.ArchivedDecisions?.Count(m => m.Decision?.Evidence?.Eligibility is not null) ?? 0) +
            (resident.RetainedDecision?.Decision?.Evidence?.Eligibility is null ? 0 : 1) +
            (resident.Decisions?.Count(r => r.Eligibility is not null) ?? 0);
        if (count == 0) return null;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Utf8);
        writer.Write(Version);
        writer.Write(checked((byte)count));
        var sites = new Dictionary<(string, string, string), int>();
        void Optional(double? value)
        {
            writer.Write(value.HasValue);
            if (value.HasValue) writer.Write(value.Value);
        }
        void Write(long id, EligibilityTrace trace)
        {
            writer.Write(id);
            writer.Write(trace.BaseRecall);
            writer.Write(trace.TravelVariation);
            writer.Write(trace.ClockAdvances);
            writer.Write(checked((byte)trace.Options.Count));
            foreach (var option in trace.Options)
            {
                var site = (option.Id, option.Name, option.Activity);
                if (sites.TryGetValue(site, out var index)) writer.Write7BitEncodedInt(index);
                else
                {
                    writer.Write7BitEncodedInt(sites.Count);
                    sites.Add(site, sites.Count);
                    writer.Write(option.Id);
                    writer.Write(option.Name);
                    writer.Write(option.Activity);
                }
                writer.Write((byte)option.Failure);
                writer.Write(option.Protected);
                writer.Write(option.Nearby);
                writer.Write(option.Familiarity);
                Optional(option.RecallDraw);
                Optional(option.Mean);
                Optional(option.Limit);
                writer.Write((byte)option.Constraint);
                Optional(option.NormalDraw);
                Optional(option.Sample);
            }
        }
        foreach (var entry in resident.Memories)
            if (entry.Decision?.Evidence is { Eligibility: { } trace } sample) Write(sample.DecisionId, trace);
        if (resident.ArchivedDecisions is { } archive)
            foreach (var entry in archive)
                if (entry.Decision?.Evidence is { Eligibility: { } trace } sample) Write(sample.DecisionId, trace);
        if (resident.RetainedDecision?.Decision?.Evidence is { Eligibility: { } last } retained) Write(retained.DecisionId, last);
        if (resident.Decisions is { } records)
            foreach (var record in records)
                if (record.Eligibility is { } trace) Write(record.DecisionId, trace);
        return stream.ToArray();
    }

    private static void Require(bool condition)
    {
        if (!condition) throw new InvalidDataException("Invalid activity eligibility evidence.");
    }

    private static Dictionary<long, EligibilityTrace> Read(byte[] bytes,
        Dictionary<string, SemanticAffordance> destinations, int eventSequence)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        using var reader = new BinaryReader(stream, Utf8);
        bool Flag() => reader.ReadByte() switch { 0 => false, 1 => true, _ => throw new InvalidDataException("Invalid eligibility flag.") };
        double? Optional() => Flag() ? reader.ReadDouble() : null;
        var sites = new List<(string Id, string Name, string Activity)>();
        var traces = new Dictionary<long, EligibilityTrace>();
        Require(reader.ReadByte() == Version);
        var decisions = reader.ReadByte();
        Require(decisions is > 0 and <= MemoryRetention.DecisionLimit + DecisionHistory.Limit);
        for (var j = 0; j < decisions; j++)
        {
            var id = reader.ReadInt64();
            var baseline = reader.ReadDouble();
            var variation = reader.ReadDouble();
            var advances = Flag();
            var count = reader.ReadByte();
            Require(count is > 0 and <= OptionLimit);
            var options = new EligibilityOption[count];
            var ids = new HashSet<string>();
            for (var i = 0; i < count; i++)
            {
                var index = reader.Read7BitEncodedInt();
                Require(index >= 0 && index <= sites.Count);
                if (index == sites.Count)
                {
                    var key = reader.ReadString();
                    var name = reader.ReadString();
                    var activity = reader.ReadString();
                    // Retired incidents leave the live catalog while their historical draws remain visible.
                    Require(key.Length <= 256 && name.Length <= 4096 && activity.Length <= 4096 &&
                        (destinations.ContainsKey(key) || key.StartsWith("respond-event-", StringComparison.Ordinal) &&
                         int.TryParse(key.AsSpan("respond-event-".Length), out var n) && n >= 0 && n < eventSequence));
                    sites.Add((key, name, activity));
                }
                var site = sites[index];
                Require(ids.Add(site.Id));
                options[i] = new(site.Id, site.Name, site.Activity, (EligibilityFailure)reader.ReadByte(),
                    Flag(), Flag(), reader.ReadDouble(), Optional(), Optional(), Optional(),
                    (TravelLimit)reader.ReadByte(), Optional(), Optional());
            }
            var trace = new EligibilityTrace(baseline, variation, advances, Array.AsReadOnly(options));
            Require(trace.Validate() && traces.TryAdd(id, trace));
        }
        Require(stream.Position == stream.Length);
        return traces;
    }

    /// <summary>Bind evidence only to the same resident's validated sample or wait record.</summary>
    internal static void Restore(ResidentMemory resident, Dictionary<string, SemanticAffordance> destinations, int eventSequence)
    {
        Dictionary<long, EligibilityTrace> traces;
        try { traces = resident.Eligibility is { } bytes ? Read(bytes, destinations, eventSequence) : []; }
        catch (Exception e) when (e is IOException or FormatException or DecoderFallbackException)
        {
            throw new InvalidDataException("Malformed activity eligibility evidence.", e);
        }
        MemoryEntry Attach(MemoryEntry entry)
        {
            if (entry.Decision is not { Evidence: { } evidence } decision) return entry;
            Require(traces.Remove(evidence.DecisionId, out var trace) == evidence.HasEligibility);
            if (trace is null) return entry;
            // The retained candidates include the winner even if it ranked below the display limit.
            Require(trace.Options.Count(o => o.Passed) == evidence.CandidateCount &&
                decision.Candidates.All(c => trace.Options.Any(o =>
                    o.Passed && o.Id == c.AffordanceId && o.Activity == c.Activity)));
            return entry with { Decision = decision with { Evidence = evidence with { Eligibility = trace } } };
        }
        for (var i = 0; i < resident.Memories.Count; i++) resident.Memories[i] = Attach(resident.Memories[i]);
        if (resident.ArchivedDecisions is { } archive)
            for (var i = 0; i < archive.Count; i++) archive[i] = Attach(archive[i]);
        if (resident.RetainedDecision is { } retained) resident.RetainedDecision = Attach(retained);
        if (resident.Decisions is { } records)
            for (var i = 0; i < records.Count; i++)
            {
                var record = records[i];
                Require(record.HasEligibility == (record.DecisionType == DecisionType.EligibilityWait));
                if (!record.HasEligibility) continue;
                Require(traces.Remove(record.DecisionId, out var trace) &&
                    trace.Options.Any(o => o.HardPassed) && trace.Options.All(o => !o.Passed));
                records[i] = record with { Eligibility = trace };
            }
        Require(traces.Count == 0);
    }
}
