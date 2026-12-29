using System.Buffers.Binary;
using System.Text;

namespace KLT.Application.Nki.Preview;

/// <summary>
/// Opens .nki / .nkm files: NISoundContainer (Kontakt 5-8), NKS v4.2 (FastLZ), or NI FC TOC monolith.
/// </summary>
public static class NksContainerReader
{
    private static readonly byte[] MonolithTocMagic = Encoding.ASCII.GetBytes("/\\ NI FC TOC  /\\");
    private const int MaxPresetBytes = 128 * 1024 * 1024;

    public sealed record OpenedPreset(
        byte[] ChunkStream,
        string ContainerType,
        bool IsEncrypted,
        string? AuthoringVersion,
        NkiMonolithTable? MonolithTable);

    public static OpenedPreset OpenFile(string filePath, NkiKeyProvider keyProvider)
    {
        var bytes = File.ReadAllBytes(filePath);
        return OpenBytes(bytes, filePath, keyProvider, depth: 0, monolith: null);
    }

    private static OpenedPreset OpenBytes(
        byte[] data,
        string filePath,
        NkiKeyProvider keyProvider,
        int depth,
        NkiMonolithTable? monolith)
    {
        if (depth > 3)
            throw new InvalidDataException("Container nesting too deep.");
        if (data.Length < 16)
            throw new InvalidDataException("NKI file too small.");

        if (NisContainerReader.LooksLikeNis(data))
        {
            var nis = NisContainerReader.Open(data, filePath, keyProvider);
            return new OpenedPreset(nis.ChunkStream, "NISoundContainer", nis.IsEncrypted, nis.AuthoringVersion, monolith);
        }

        if (TryReadMonolith(data, filePath, out var table, out var presetBytes))
        {
            return OpenBytes(presetBytes!, filePath, keyProvider, depth + 1, depth == 0 ? table : monolith);
        }

        uint magic = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0, 4));
        if (magic is 0x7FA89012 or 0x1290A87F or 0x10874353 or 0x53438710 or 0xA4D6E55A or 0x5AE5D6A4 or 0xB36EE55E or 0x5EE56EB3)
        {
            bool bigEndian = magic is 0x1290A87F or 0x53438710 or 0x5AE5D6A4 or 0x5EE56EB3;
            uint compressedLen = ReadU32(data.AsSpan(4, 4), bigEndian);
            ushort headerVersion = ReadU16(data.AsSpan(8, 2), bigEndian);
            if (headerVersion > 271 && data.Length >= 222)
            {
                uint decompressedLen = ReadU32(data.AsSpan(218, 4), bigEndian);
                if (decompressedLen == 0 || decompressedLen > MaxPresetBytes)
                    throw new InvalidDataException($"Invalid NKS v4.2 decompressed length: {decompressedLen}.");
                int payloadStart = 222;
                int payloadLen = (int)Math.Min(compressedLen, (uint)(data.Length - payloadStart));
                var expanded = FastLzDecompressor.Expand(data.AsSpan(payloadStart, payloadLen), (int)decompressedLen);
                return new OpenedPreset(expanded, "NKSv4.2", false, "4.2+", monolith);
            }

            throw new NotSupportedException($"Legacy NKS container header version {headerVersion} (Kontakt 1-4.1 XML) is not supported.");
        }

        throw new InvalidDataException($"Unrecognized NKI container magic: 0x{magic:X8}.");
    }

    private static bool TryReadMonolith(
        byte[] data,
        string filePath,
        out NkiMonolithTable? table,
        out byte[]? presetBytes)
    {
        table = null;
        presetBytes = null;

        int tocIdx = data.AsSpan(0, Math.Min(data.Length, 1024 * 1024)).IndexOf(MonolithTocMagic);
        if (tocIdx < 0)
            return false;

        if (data.Length < tocIdx + 16 + 592)
            return false;

        long fileSectionOffset = tocIdx + 16 + 592;
        var items = new List<NkiMonolithItem>();

        int sentinelPos = tocIdx - 24;
        if (sentinelPos < 8)
            return false;

        ulong sentinel = BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(sentinelPos, 8));
        if (sentinel != 0xF1F1_F1F1_F1F1_F1F1UL)
            return false;

        const int entryStride = 616;
        int entryTableStart = sentinelPos % entryStride;
        int cur = entryTableStart;
        if (cur == 0 && data.Length > 600 && BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(0, 8)) == 1 && data[8] != 0)
            cur = 8;

        for (int i = 0; i < 10_000 && cur + entryStride <= sentinelPos; i++)
        {
            var nameSpan = data.AsSpan(cur, 600);
            int nul = FindUtf16Null(nameSpan);
            string name = Encoding.Unicode.GetString(nameSpan[..nul]);
            ulong endOff = BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(cur + 608, 8));
            ulong startOff = i == 0 ? 0 : (ulong)items[^1].Offset + (ulong)items[^1].Size;
            long absStart = fileSectionOffset + (long)startOff;
            long size = (long)(endOff - startOff);
            if (!string.IsNullOrEmpty(name) && size >= 0 && absStart + size <= data.Length)
            {
                items.Add(new NkiMonolithItem
                {
                    Filename = name,
                    Offset = absStart,
                    Size = size
                });
            }
            cur += entryStride;
        }

        var preset = items.FirstOrDefault(x =>
            x.Filename.EndsWith(".nki", StringComparison.OrdinalIgnoreCase) ||
            x.Filename.EndsWith(".nkm", StringComparison.OrdinalIgnoreCase) ||
            x.Filename.EndsWith(".nkb", StringComparison.OrdinalIgnoreCase));

        if (preset == null)
            return false;

        table = new NkiMonolithTable
        {
            FilePath = filePath,
            FileSectionOffset = fileSectionOffset,
            Items = items
        };
        presetBytes = data.AsSpan((int)preset.Offset, (int)preset.Size).ToArray();
        return true;
    }

    private static int FindUtf16Null(ReadOnlySpan<byte> span)
    {
        for (int i = 0; i + 1 < span.Length; i += 2)
        {
            if (span[i] == 0 && span[i + 1] == 0)
                return i;
        }
        return span.Length - (span.Length % 2);
    }

    private static ushort ReadU16(ReadOnlySpan<byte> s, bool be) =>
        be ? BinaryPrimitives.ReadUInt16BigEndian(s) : BinaryPrimitives.ReadUInt16LittleEndian(s);

    private static uint ReadU32(ReadOnlySpan<byte> s, bool be) =>
        be ? BinaryPrimitives.ReadUInt32BigEndian(s) : BinaryPrimitives.ReadUInt32LittleEndian(s);
}
