using System.Buffers;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Text.Json;

namespace IsometricTownSimulation.Intelligence.Memory;

/// <summary>Preserves the v2 header and ordinary JSON layout. Full histories can exceed the
/// storage limit, so large snapshots compress only the resident array, one resident at a time.</summary>
internal static class MemorySnapshot
{
    internal const int CharacterLimit = 32_000_000;
    private const int ResidentByteLimit = 1_048_576;
    private const int TotalByteLimit = 96_000_000;

    // Each gzip member ends in the original byte count (ISIZE). Bound it before decoding
    // and verify the stream ends there, even for a malformed or truncated member.
    private static int BlockSize(byte[] block, ref int total)
    {
        var length = block is { Length: >= 18 } ? BinaryPrimitives.ReadInt32LittleEndian(block.AsSpan(^4)) : 0;
        if (length is <= 0 or > ResidentByteLimit || (total += length) > TotalByteLimit)
            throw new InvalidDataException("Invalid resident history size.");
        return length;
    }

    internal static string Serialize(WorldMemory data)
    {
        var context = IntelligenceJsonContext.Default;
        var evidenceBytes = 0;
        foreach (var resident in data.Residents)
        {
            resident.Eligibility = EligibilityArchive.Capture(resident);
            evidenceBytes += resident.Eligibility?.Length ?? 0;
        }

        // Avoid constructing a huge temporary UTF-16 string for a densely populated town.
        if (evidenceBytes <= CharacterLimit / 4)
        {
            var plain = JsonSerializer.Serialize(data, context.WorldMemory);
            if (plain.Length <= CharacterLimit) return plain;
        }

        var residents = data.Residents;
        var packed = new byte[residents.Count][];
        var total = 0;
        using var buffer = new MemoryStream();
        for (var i = 0; i < packed.Length; i++)
        {
            buffer.SetLength(0);
            using (var gzip = new GZipStream(buffer, CompressionLevel.Fastest, leaveOpen: true))
                JsonSerializer.Serialize(gzip, residents[i], context.ResidentMemory);
            packed[i] = buffer.ToArray();
            BlockSize(packed[i], ref total);
        }
        try
        {
            data.PackedResidents = packed;
            data.Residents = [];
            var json = JsonSerializer.Serialize(data, context.WorldMemory);
            return json.Length <= CharacterLimit ? json : throw new InvalidDataException("Town exceeds the save limit.");
        }
        finally
        {
            data.Residents = residents;
            data.PackedResidents = null;
        }
    }

    internal static void UnpackResidents(WorldMemory data, int capacity)
    {
        if (data.PackedResidents is not { } packed) return;
        if (packed.Length != capacity || data.Residents is not { Count: 0 })
            throw new InvalidDataException("Invalid packed resident list.");
        var scratch = ArrayPool<byte>.Shared.Rent(ResidentByteLimit);
        try
        {
            var total = 0;
            foreach (var block in packed)
            {
                var length = BlockSize(block, ref total);
                using var buffer = new MemoryStream(block, writable: false);
                using var gzip = new GZipStream(buffer, CompressionMode.Decompress);
                if (gzip.ReadAtLeast(scratch, length, throwOnEndOfStream: false) != length || gzip.ReadByte() != -1)
                    throw new InvalidDataException("Invalid compressed resident history.");
                data.Residents.Add(JsonSerializer.Deserialize(scratch.AsSpan(0, length),
                    IntelligenceJsonContext.Default.ResidentMemory) ?? throw new InvalidDataException("Missing resident."));
            }
            data.PackedResidents = null;
        }
        finally { ArrayPool<byte>.Shared.Return(scratch); }
    }
}
