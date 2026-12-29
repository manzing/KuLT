using System.Buffers.Binary;
using System.Text;
using NKXTool.Core.Cryptography;

namespace KLT.Application.Nki.Preview;

public sealed class SimpleNkxEntry
{
    public string RelativePath { get; init; } = string.Empty;
    public long DataOffset { get; init; }
    public long Size { get; init; }
    public bool IsEncrypted { get; init; }
    public int KeyIndex { get; init; }
}

/// <summary>
/// Lightweight random-access NKX/NKR reader with lazy per-entry decryption.
/// Reuses NKXTool.Core.Cryptography.NkxKeystream.
/// </summary>
public sealed class SimpleNkxReader : IDisposable
{
    private const uint ChunkContainerMagic = 0x5e70ac54;
    private const uint ChunkAudioDataMagic = 0x16ccf80a;
    private const uint ChunkResourceDataMagic = 0x2ae905fa;
    private const uint ChunkScriptDataMagic = 0x4916e63c;
    private const uint FileRecordIdXorMask = 0x1F4E0C8D;
    private const ushort VersionLegacy = 0x0100;
    private const int KeyIndexNone = 0xFF;
    private const int LegacyKeyIndexMax = 0x1F;
    private const int LegacyRecordStride = 135;
    private const int MaxRootNameBytes = 4096;
    private const ushort RecordTypeDirectory = 1;

    private readonly string _filePath;
    private readonly FileStream _stream;
    private readonly Dictionary<string, SimpleNkxEntry> _entriesByPath = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<SimpleNkxEntry>> _entriesByName = new(StringComparer.OrdinalIgnoreCase);
    private bool _isContainerEncrypted;

    public string FilePath => _filePath;
    public int EntryCount => _entriesByPath.Count;
    public IEnumerable<SimpleNkxEntry> Entries => _entriesByPath.Values;

    public SimpleNkxReader(string filePath)
    {
        _filePath = Path.GetFullPath(filePath);
        _stream = new FileStream(_filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 64 * 1024);
        ParseContainer();
    }

    public SimpleNkxEntry? Find(string relativeOrName)
    {
        string norm = Normalize(relativeOrName);
        if (_entriesByPath.TryGetValue(norm, out var exact))
            return exact;

        foreach (var (key, entry) in _entriesByPath)
        {
            if (key.EndsWith("/" + norm, StringComparison.OrdinalIgnoreCase))
                return entry;
        }

        string fileName = Path.GetFileName(norm);
        if (_entriesByName.TryGetValue(fileName, out var list) && list.Count > 0)
            return list[0];

        return null;
    }

    public byte[] ReadEntryBytes(SimpleNkxEntry entry, byte[]? keystream)
    {
        var buffer = new byte[entry.Size];
        lock (_stream)
        {
            _stream.Seek(entry.DataOffset, SeekOrigin.Begin);
            _stream.ReadExactly(buffer);
        }

        if (entry.IsEncrypted)
        {
            if (entry.KeyIndex >= 0 && entry.KeyIndex <= LegacyKeyIndexMax)
            {
                var legacyKey = NkxKeystream.CreateLegacyKey(entry.KeyIndex);
                NkxKeystream.ApplyKeystream(legacyKey, 0, buffer);
            }
            else if (keystream != null)
            {
                NkxKeystream.ApplyKeystream(keystream, 0, buffer);
            }
            else
            {
                throw new InvalidOperationException($"Missing decryption keystream for encrypted archive entry '{entry.RelativePath}' in '{_filePath}'.");
            }
        }

        return buffer;
    }

    public bool CanDecryptWithKeystream(byte[] keystream)
    {
        var probes = _entriesByPath.Values
            .Where(e => e.IsEncrypted && e.KeyIndex > LegacyKeyIndexMax && e.Size >= 16)
            .Take(4)
            .ToList();

        if (probes.Count == 0)
            return true;

        foreach (var p in probes)
        {
            var head = new byte[Math.Min(16, (int)p.Size)];
            lock (_stream)
            {
                _stream.Seek(p.DataOffset, SeekOrigin.Begin);
                _stream.ReadExactly(head);
            }

            NkxKeystream.ApplyKeystream(keystream, 0, head);
            if (LooksLikeKnownPayload(head))
                return true;
        }

        return false;
    }

    private static bool LooksLikeKnownPayload(ReadOnlySpan<byte> head)
    {
        if (head.Length < 4) return false;
        if (head.Length >= 8 && head[0] == 0x01 && head[1] == 0xA8 && head[2] == 0x9E && head[3] == 0xD6)
            return true;
        if (head[0] == 'R' && head[1] == 'I' && head[2] == 'F' && head[3] == 'F')
            return true;
        if (head[0] == 'F' && head[1] == 'O' && head[2] == 'R' && head[3] == 'M')
            return true;
        if (head[0] == 0x89 && head[1] == 'P' && head[2] == 'N' && head[3] == 'G')
            return true;
        if (head[0] == '%' && head[1] == 'P' && head[2] == 'D' && head[3] == 'F')
            return true;
        if (head[0] == 'P' && head[1] == 'K' && head[2] == 0x03 && head[3] == 0x04)
            return true;
        return false;
    }

    private void ParseContainer()
    {
        if (_stream.Length < 32)
            throw new InvalidDataException("Archive too small.");

        Span<byte> hdr = stackalloc byte[32];
        _stream.ReadExactly(hdr);

        uint magic = BinaryPrimitives.ReadUInt32LittleEndian(hdr[..4]);
        ushort version = BinaryPrimitives.ReadUInt16LittleEndian(hdr.Slice(4, 2));
        ushort keyId = BinaryPrimitives.ReadUInt16LittleEndian(hdr.Slice(6, 2));

        if (magic != ChunkContainerMagic)
        {
            long embeddedRoot = FindEmbeddedRootDirectory();
            if (embeddedRoot >= 0)
            {
                _stream.Seek(embeddedRoot + 4, SeekOrigin.Begin);
                Span<byte> vh = stackalloc byte[4];
                _stream.ReadExactly(vh);
                ushort embVer = BinaryPrimitives.ReadUInt16LittleEndian(vh[..2]);
                ushort embKey = BinaryPrimitives.ReadUInt16LittleEndian(vh.Slice(2, 2));
                _isContainerEncrypted = embKey != 0;
                ParseDirectoryRecursive(embeddedRoot, string.Empty, embVer);
                return;
            }
            throw new InvalidDataException($"Unsupported NKX magic: 0x{magic:X8}");
        }

        _isContainerEncrypted = keyId != 0;

        if (version == VersionLegacy)
        {
            ParseDirectoryRecursive(0, string.Empty, version);
            return;
        }

        bool looksLikeFlatDir = false;
        uint entryCount = BinaryPrimitives.ReadUInt32LittleEndian(hdr.Slice(14, 4));
        if (entryCount is > 0 and < 1_000_000)
        {
            ushort firstRecSize = BinaryPrimitives.ReadUInt16LittleEndian(hdr.Slice(0x16, 2));
            ushort firstRecType = BinaryPrimitives.ReadUInt16LittleEndian(hdr.Slice(0x1C, 2));
            if (firstRecSize >= 10 && firstRecSize < 2048 && firstRecType is 1 or 2 or 3 && 0x16 + firstRecSize <= _stream.Length)
                looksLikeFlatDir = true;
        }

        if (looksLikeFlatDir)
        {
            ParseDirectoryRecursive(0, string.Empty, version);
            return;
        }

        uint dirChunkOffset = BinaryPrimitives.ReadUInt32LittleEndian(hdr.Slice(0x18, 4));
        if (dirChunkOffset >= 0x1e && dirChunkOffset + 22 <= _stream.Length && IsExpectedChunkAt(dirChunkOffset, isDirectory: true))
        {
            long rootNameByteLen = (long)dirChunkOffset - 0x1e;
            string rootName = string.Empty;
            if (rootNameByteLen > 0 && rootNameByteLen % 2 == 0 &&
                rootNameByteLen <= MaxRootNameBytes && 0x1e + rootNameByteLen <= _stream.Length)
            {
                var rootNameBytes = new byte[rootNameByteLen];
                _stream.Seek(0x1e, SeekOrigin.Begin);
                _stream.ReadExactly(rootNameBytes);
                rootName = Encoding.Unicode.GetString(rootNameBytes).TrimEnd('\0');
            }

            ParseDirectoryRecursive(dirChunkOffset, rootName, version);
            return;
        }

        ParseDirectoryRecursive(0, string.Empty, version);
    }

    private long FindEmbeddedRootDirectory()
    {
        const int scanLen = 64 * 1024;
        int len = (int)Math.Min(scanLen, _stream.Length);
        if (len < 22) return -1;

        var buf = new byte[len];
        _stream.Seek(0, SeekOrigin.Begin);
        int read = _stream.Read(buf, 0, len);
        for (int i = 0; i <= read - 22; i++)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(buf.AsSpan(i, 4)) != ChunkContainerMagic)
                continue;
            ushort v = BinaryPrimitives.ReadUInt16LittleEndian(buf.AsSpan(i + 4, 2));
            if (v is 0x0110 or 0x0111 or 0x0401 or 0x0100)
                return i;
        }
        return -1;
    }

    private long ParseDirectoryRecursive(long chunkOffset, string currentPath, ushort version)
    {
        if (chunkOffset < 0 || chunkOffset >= _stream.Length) return chunkOffset;

        _stream.Seek(chunkOffset, SeekOrigin.Begin);
        Span<byte> dirHdr = stackalloc byte[22];
        if (_stream.Read(dirHdr) < 22) return chunkOffset;

        uint dirMagic = BinaryPrimitives.ReadUInt32LittleEndian(dirHdr[..4]);
        if (dirMagic != ChunkContainerMagic) return chunkOffset;

        uint entryCount = BinaryPrimitives.ReadUInt32LittleEndian(dirHdr.Slice(14, 4));
        if (entryCount > 1_000_000) return chunkOffset;

        long entriesStart = chunkOffset + 22;
        var records = new List<(uint id, ushort type, string name)>(Math.Min((int)entryCount, 4096));

        if (version == VersionLegacy)
            ReadLegacyRecords(entriesStart, entryCount, records);
        else
            ReadModernRecords(entriesStart, entryCount, records);

        long dataCur = _stream.Position;
        Span<byte> probe = stackalloc byte[32];
        foreach (var fileRec in records.Where(r => r.type != RecordTypeDirectory))
        {
            long chunkStart = ResolveOffset(fileRec.id ^ FileRecordIdXorMask, fileRec.id, dataCur, isDirectory: false);
            if (chunkStart <= 0 || chunkStart >= _stream.Length - 22) break;

            _stream.Seek(chunkStart, SeekOrigin.Begin);
            if (_stream.Read(probe) < 22) break;

            uint chunkMagic = BinaryPrimitives.ReadUInt32LittleEndian(probe[..4]);
            int chunkKeyIndex = (int)BinaryPrimitives.ReadUInt32LittleEndian(probe.Slice(10, 4));
            bool isEnc = _isContainerEncrypted || chunkKeyIndex != KeyIndexNone;

            long itemSize;
            int headerLen;
            if (chunkMagic == ChunkResourceDataMagic)
            {
                itemSize = BinaryPrimitives.ReadUInt32LittleEndian(probe.Slice(14, 4));
                headerLen = 22;
            }
            else if (chunkMagic == ChunkAudioDataMagic)
            {
                itemSize = BinaryPrimitives.ReadUInt32LittleEndian(probe.Slice(19, 4));
                headerLen = 31;
            }
            else if (chunkMagic == ChunkScriptDataMagic)
            {
                itemSize = BinaryPrimitives.ReadUInt32LittleEndian(probe.Slice(19, 4));
                headerLen = 27;
            }
            else
            {
                break;
            }

            if (itemSize < 0 || chunkStart + headerLen + itemSize > _stream.Length) break;

            string rel = JoinPath(currentPath, fileRec.name);
            string norm = Normalize(rel);
            var entry = new SimpleNkxEntry
            {
                RelativePath = norm,
                DataOffset = chunkStart + headerLen,
                Size = itemSize,
                IsEncrypted = isEnc,
                KeyIndex = chunkKeyIndex
            };

            _entriesByPath.TryAdd(norm, entry);
            string fileName = Path.GetFileName(norm);
            if (!_entriesByName.TryGetValue(fileName, out var list))
            {
                list = new List<SimpleNkxEntry>(1);
                _entriesByName[fileName] = list;
            }
            list.Add(entry);

            dataCur = chunkStart + headerLen + itemSize;
        }

        foreach (var sub in records.Where(r => r.type == RecordTypeDirectory))
        {
            long subOffset = ResolveOffset(sub.id, sub.id ^ FileRecordIdXorMask, dataCur, isDirectory: true);
            string subPath = JoinPath(currentPath, sub.name);
            dataCur = ParseDirectoryRecursive(subOffset, subPath, version);
        }

        return dataCur;
    }

    private long ResolveOffset(uint primary, uint secondary, long fallback, bool isDirectory)
    {
        if (IsExpectedChunkAt(primary, isDirectory)) return primary;
        if (IsExpectedChunkAt(secondary, isDirectory)) return secondary;
        if (IsExpectedChunkAt(fallback, isDirectory)) return fallback;
        return -1;
    }

    private bool IsExpectedChunkAt(long offset, bool isDirectory)
    {
        if (offset < 0 || offset + 4 > _stream.Length) return false;
        _stream.Seek(offset, SeekOrigin.Begin);
        Span<byte> m = stackalloc byte[4];
        if (_stream.Read(m) < 4) return false;
        uint magic = BinaryPrimitives.ReadUInt32LittleEndian(m);
        return isDirectory
            ? magic == ChunkContainerMagic
            : magic is ChunkAudioDataMagic or ChunkResourceDataMagic or ChunkScriptDataMagic;
    }

    private void ReadModernRecords(long start, uint count, List<(uint id, ushort type, string name)> records)
    {
        _stream.Seek(start, SeekOrigin.Begin);
        Span<byte> sizeBuf = stackalloc byte[2];
        for (uint i = 0; i < count; i++)
        {
            if (_stream.Read(sizeBuf) < 2) break;
            ushort recSize = BinaryPrimitives.ReadUInt16LittleEndian(sizeBuf);
            int dataLen = recSize - 2;
            if (dataLen < 6) break;
            var recBuf = new byte[dataLen];
            if (_stream.Read(recBuf) < dataLen) break;
            uint id = BinaryPrimitives.ReadUInt32LittleEndian(recBuf.AsSpan(0, 4));
            ushort type = BinaryPrimitives.ReadUInt16LittleEndian(recBuf.AsSpan(4, 2));
            string name = Encoding.Unicode.GetString(recBuf.AsSpan(6)).TrimEnd('\0');
            records.Add((id, type, name));
        }
    }

    private void ReadLegacyRecords(long start, uint count, List<(uint id, ushort type, string name)> records)
    {
        int stride = LegacyRecordStride;
        if (count > 0)
        {
            var probe = new byte[Math.Min(_stream.Length - start, 2 * (LegacyRecordStride + 1) + 8)];
            _stream.Seek(start, SeekOrigin.Begin);
            int read = _stream.Read(probe);
            foreach (int cand in new[] { LegacyRecordStride, LegacyRecordStride + 1 })
            {
                if (read < cand) continue;
                ushort type = BinaryPrimitives.ReadUInt16LittleEndian(probe.AsSpan(cand - 2, 2));
                if (type is 1 or 2 or 3)
                {
                    stride = cand;
                    break;
                }
            }
        }

        var rec = new byte[stride];
        for (uint i = 0; i < count; i++)
        {
            _stream.Seek(start + i * stride, SeekOrigin.Begin);
            if (_stream.Read(rec) < stride) break;
            int end = Array.IndexOf(rec, (byte)0, 0, Math.Min(stride - 6, rec.Length));
            if (end < 0) end = stride - 6;
            string name = Encoding.Latin1.GetString(rec, 0, end);
            uint id = BinaryPrimitives.ReadUInt32LittleEndian(rec.AsSpan(stride - 6, 4));
            ushort type = BinaryPrimitives.ReadUInt16LittleEndian(rec.AsSpan(stride - 2, 2));
            records.Add((id, type, name));
        }

        _stream.Seek(start + (long)count * stride, SeekOrigin.Begin);
    }

    private static string JoinPath(string parent, string name)
    {
        if (string.IsNullOrEmpty(parent)) return name;
        if (name.StartsWith(parent + "\\", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith(parent + "/", StringComparison.OrdinalIgnoreCase))
            return name;
        return parent + "/" + name;
    }

    private static string Normalize(string path) =>
        path.Replace('\\', '/').Replace('|', '/').TrimStart('/');

    public void Dispose() => _stream.Dispose();
}
