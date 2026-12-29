using System.Buffers.Binary;
using System.Text;
using NKXTool.Core.Cryptography;

namespace KLT.Application.Nki.Preview;

public sealed record NisOpenedPayload(byte[] ChunkStream, bool IsEncrypted, string? AuthoringVersion);

/// <summary>
/// Minimal reader for Native Instruments NISound containers (magic "hsin")
/// traversing AppSpecific -> BNISoundPreset -> EncryptionItem -> SubtreeItem -> PresetChunkItem.
/// </summary>
public static class NisContainerReader
{
    private const int MaxExpandedSubtreeBytes = 128 * 1024 * 1024;
    private const int MaxDepth = 64;

    private sealed class ItemDataLayer
    {
        public string DomainId { get; init; } = string.Empty;
        public uint ItemId { get; init; }
        public ItemDataLayer? Inner { get; init; }
        public byte[] Data { get; init; } = [];
    }

    private sealed class ItemContainer
    {
        public ItemDataLayer Data { get; init; } = null!;
        public List<ItemContainer> Children { get; init; } = [];

        public ItemDataLayer? FindData(string domain, uint itemId)
        {
            for (var cur = Data; cur != null; cur = cur.Inner)
            {
                if (cur.DomainId == domain && cur.ItemId == itemId)
                    return cur;
            }
            foreach (var child in Children)
            {
                var found = child.FindData(domain, itemId);
                if (found != null)
                    return found;
            }
            return null;
        }
    }

    public static bool LooksLikeNis(ReadOnlySpan<byte> head)
    {
        return head.Length >= 16 &&
               head[12] == (byte)'h' &&
               head[13] == (byte)'s' &&
               head[14] == (byte)'i' &&
               head[15] == (byte)'n';
    }

    public static NisOpenedPayload Open(byte[] data, string filePath, NkiKeyProvider keyProvider)
    {
        var root = ReadContainer(data, 0, out _);
        return ExtractPayload(root, filePath, keyProvider, depth: 0, version: null);
    }

    private static NisOpenedPayload ExtractPayload(
        ItemContainer container,
        string filePath,
        NkiKeyProvider keyProvider,
        int depth,
        string? version)
    {
        if (depth > 4)
            throw new InvalidDataException("NISound nesting too deep.");

        var appSpecific = container.FindData("NISD", 0x75);
        if (appSpecific != null)
        {
            string? appVer = TryReadAppSpecificVersion(appSpecific.Data) ?? version;
            if (appSpecific.Inner == null)
                throw new InvalidDataException("AppSpecific subtree missing.");
            var innerBytes = ReadSubtreeItem(appSpecific.Inner.Data, keystream: null);
            var innerContainer = ReadContainer(innerBytes, 0, out _);
            return ExtractPayload(innerContainer, filePath, keyProvider, depth + 1, appVer);
        }

        var encItem = container.FindData("NISD", 0x74);
        if (encItem != null)
        {
            if (encItem.Data.Length < 5)
                throw new InvalidDataException("Truncated EncryptionItem.");
            uint encVersion = BinaryPrimitives.ReadUInt32LittleEndian(encItem.Data.AsSpan(0, 4));
            if (encVersion != 1)
                throw new InvalidDataException($"Unsupported EncryptionItem version: {encVersion}.");
            bool isEncrypted = encItem.Data[4] != 0;
            if (encItem.Inner == null)
                throw new InvalidDataException("EncryptionItem subtree missing.");

            byte[] innerBytes = isEncrypted
                ? DecryptSubtree(encItem.Inner.Data, filePath, keyProvider)
                : ReadSubtreeItem(encItem.Inner.Data, keystream: null);

            var innerContainer = ReadContainer(innerBytes, 0, out _);
            var chunkLayer = innerContainer.FindData("NISD", 0x6D)
                ?? throw new InvalidDataException("PresetChunkItem (0x6D) not found inside decrypted subtree.");

            return new NisOpenedPayload(ReadPresetChunkItem(chunkLayer.Data), isEncrypted, version);
        }

        var directChunk = container.FindData("NISD", 0x6D);
        if (directChunk != null)
            return new NisOpenedPayload(ReadPresetChunkItem(directChunk.Data), false, version);

        throw new InvalidDataException("No PresetChunkItem or EncryptionItem found in NISound container.");
    }

    private static byte[] DecryptSubtree(byte[] subtreeData, string filePath, NkiKeyProvider keyProvider)
    {
        var candidates = keyProvider.GetCandidateKeystreams(filePath);
        if (candidates.Count == 0)
            throw new InvalidOperationException($"Encrypted .nki requires HU/JDX key (none found in nearby .nicnt, registry, or nklibs.db) for '{filePath}'.");

        Exception? lastErr = null;
        foreach (var candidate in candidates)
        {
            try
            {
                var bytes = ReadSubtreeItem(subtreeData, candidate.Keystream);
                if (LooksLikeNis(bytes))
                    return bytes;
            }
            catch (Exception ex)
            {
                lastErr = ex;
            }
        }

        throw new InvalidOperationException(
            $"None of the {candidates.Count} candidate keystream(s) decrypted '{filePath}'." +
            (lastErr != null ? $" Last error: {lastErr.Message}" : string.Empty));
    }

    private static byte[] ReadSubtreeItem(byte[] data, byte[]? keystream)
    {
        if (data.Length < 5)
            throw new InvalidDataException("Truncated SubtreeItem.");
        uint ver = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0, 4));
        if (ver != 1)
            throw new InvalidDataException($"Unsupported SubtreeItem version: {ver}.");

        bool isCompressed = data[4] != 0;
        if (!isCompressed)
        {
            if (keystream != null)
                throw new InvalidDataException("Unsupported uncompressed encrypted subtree.");
            if (data.Length < 13)
                throw new InvalidDataException("Truncated uncompressed SubtreeItem.");
            ulong len = BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(5, 8));
            if (len > (ulong)(data.Length - 5))
                throw new InvalidDataException("Uncompressed SubtreeItem length out of bounds.");
            return data.AsSpan(5, (int)len).ToArray();
        }

        if (data.Length < 13)
            throw new InvalidDataException("Truncated compressed SubtreeItem header.");
        uint expandedSize = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(5, 4));
        uint compressedSize = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(9, 4));
        if (expandedSize == 0 || expandedSize > MaxExpandedSubtreeBytes)
            throw new InvalidDataException($"Invalid expanded SubtreeItem size: {expandedSize}.");
        if (13L + compressedSize > data.Length)
            throw new InvalidDataException("Truncated compressed SubtreeItem payload.");

        var compressed = data.AsSpan(13, (int)compressedSize).ToArray();
        if (keystream != null)
            NkxKeystream.ApplyKeystream(keystream, 0, compressed);

        return FastLzDecompressor.Expand(compressed, (int)expandedSize);
    }

    private static byte[] ReadPresetChunkItem(byte[] data)
    {
        if (data.Length < 20)
            throw new InvalidDataException("Truncated PresetChunkItem.");
        uint ver1 = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0, 4));
        uint ver2 = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8, 4));
        ulong size = BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(12, 8));
        if (ver1 != 1 || ver2 != 1)
            throw new InvalidDataException($"Unsupported PresetChunkItem version: {ver1}/{ver2}.");
        if (20UL + size > (ulong)data.Length)
            throw new InvalidDataException("PresetChunkItem payload truncated.");
        return data.AsSpan(20, (int)size).ToArray();
    }

    private static string? TryReadAppSpecificVersion(byte[] data)
    {
        try
        {
            if (data.Length < 12) return null;
            uint propVer = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0, 4));
            if (propVer != 1) return null;
            int pos = 8;
            return KontaktChunkReader.ReadUtf16LenString(data, ref pos);
        }
        catch
        {
            return null;
        }
    }

    private static ItemContainer ReadContainer(ReadOnlySpan<byte> buf, int offset, out int nextOffset, int depth = 0)
    {
        if (depth > MaxDepth)
            throw new InvalidDataException("NIS container depth exceeded.");
        if (offset + 40 > buf.Length)
            throw new InvalidDataException($"Truncated NIS item header at offset {offset}.");

        ulong totalLength = BinaryPrimitives.ReadUInt64LittleEndian(buf.Slice(offset, 8));
        uint version = BinaryPrimitives.ReadUInt32LittleEndian(buf.Slice(offset + 8, 4));
        if (version != 1)
            throw new InvalidDataException($"Unsupported NIS item header version: {version}.");
        if (buf[offset + 12] != (byte)'h' || buf[offset + 13] != (byte)'s' ||
            buf[offset + 14] != (byte)'i' || buf[offset + 15] != (byte)'n')
            throw new InvalidDataException($"Invalid NIS magic at offset {offset}.");

        if (totalLength < 40 || (ulong)offset + totalLength > (ulong)buf.Length)
            throw new InvalidDataException($"Invalid NIS item length {totalLength} at offset {offset}.");

        int bodyStart = offset + 40;
        int bodyEnd = offset + (int)totalLength;
        nextOffset = bodyEnd;

        int pos = bodyStart;
        var dataLayer = ReadDataLayer(buf, ref pos, bodyEnd, 0);

        var children = new List<ItemContainer>();
        if (pos + 8 <= bodyEnd)
        {
            uint childTableVer = BinaryPrimitives.ReadUInt32LittleEndian(buf.Slice(pos, 4));
            uint childCount = BinaryPrimitives.ReadUInt32LittleEndian(buf.Slice(pos + 4, 4));
            pos += 8;
            if (childTableVer == 1)
            {
                for (uint i = 0; i < childCount; i++)
                {
                    if (pos + 12 > bodyEnd)
                        throw new InvalidDataException("Truncated NIS child table row.");
                    pos += 12;
                    var child = ReadContainer(buf, pos, out int childEnd, depth + 1);
                    children.Add(child);
                    pos = childEnd;
                }
            }
        }

        return new ItemContainer { Data = dataLayer, Children = children };
    }

    private static ItemDataLayer ReadDataLayer(ReadOnlySpan<byte> buf, ref int pos, int limit, int depth)
    {
        if (depth > MaxDepth)
            throw new InvalidDataException("NIS ItemData depth exceeded.");
        if (pos + 20 > limit)
            throw new InvalidDataException("Truncated NIS ItemData header.");

        ulong length = BinaryPrimitives.ReadUInt64LittleEndian(buf.Slice(pos, 8));
        Span<byte> dom = stackalloc byte[4];
        buf.Slice(pos + 8, 4).CopyTo(dom);
        dom.Reverse();
        string domainId = Encoding.ASCII.GetString(dom);
        uint itemId = BinaryPrimitives.ReadUInt32LittleEndian(buf.Slice(pos + 12, 4));
        uint version = BinaryPrimitives.ReadUInt32LittleEndian(buf.Slice(pos + 16, 4));

        if (version != 1)
            throw new InvalidDataException($"Unsupported NIS ItemData version: {version}.");
        if (length < 20 || (ulong)pos + length > (ulong)limit)
            throw new InvalidDataException("Invalid NIS ItemData length.");

        int bodyStart = pos + 20;
        int bodyEnd = pos + (int)length;
        pos = bodyEnd;

        if (domainId == "NISD" && itemId == 0x01)
        {
            return new ItemDataLayer
            {
                DomainId = domainId,
                ItemId = itemId,
                Inner = null,
                Data = buf.Slice(bodyStart, bodyEnd - bodyStart).ToArray()
            };
        }

        int innerPos = bodyStart;
        var inner = ReadDataLayer(buf, ref innerPos, bodyEnd, depth + 1);
        return new ItemDataLayer
        {
            DomainId = domainId,
            ItemId = itemId,
            Inner = inner,
            Data = buf.Slice(innerPos, bodyEnd - innerPos).ToArray()
        };
    }
}
