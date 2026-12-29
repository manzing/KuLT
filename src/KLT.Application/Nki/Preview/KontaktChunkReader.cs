using System.Buffers.Binary;
using System.Text;

namespace KLT.Application.Nki.Preview;

public readonly record struct KontaktChunk(ushort Id, byte[] Data);

public sealed class StructuredObject
{
    public ushort Version { get; init; }
    public bool IsStructured { get; init; }
    public byte[] PublicData { get; init; } = [];
    public byte[] PrivateData { get; init; } = [];
    public List<KontaktChunk> Children { get; init; } = [];

    public KontaktChunk? FindFirst(ushort id)
    {
        foreach (var child in Children)
        {
            if (child.Id == id)
                return child;
        }
        return null;
    }

    public static StructuredObject Read(ReadOnlySpan<byte> data) => ReadAt(data, 0, out _);

    public static StructuredObject ReadAt(ReadOnlySpan<byte> data, int offset, out int nextOffset)
    {
        if (offset + 3 > data.Length)
            throw new InvalidDataException($"StructuredObject truncated at offset {offset}.");

        bool isStructured = data[offset] != 0;
        ushort version = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset + 1, 2));
        if (!isStructured)
        {
            nextOffset = data.Length;
            return new StructuredObject
            {
                IsStructured = false,
                Version = version,
                PublicData = data[(offset + 3)..].ToArray()
            };
        }

        int pos = offset + 3;
        int privateLen = ReadI32(data, ref pos, "StructuredObject private length");
        var privateData = ReadBytes(data, ref pos, privateLen, "StructuredObject private data");

        int publicLen = ReadI32(data, ref pos, "StructuredObject public length");
        var publicData = ReadBytes(data, ref pos, publicLen, "StructuredObject public data");

        int childrenLen = ReadI32(data, ref pos, "StructuredObject children length");
        if (childrenLen < 0 || pos + childrenLen > data.Length)
            throw new InvalidDataException($"StructuredObject children truncated: declared {childrenLen}, available {data.Length - pos}.");

        var children = new List<KontaktChunk>();
        int childrenEnd = pos + childrenLen;
        while (pos < childrenEnd)
        {
            if (childrenEnd - pos < 6)
                throw new InvalidDataException("Truncated StructuredObject child chunk header.");
            ushort id = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(pos, 2));
            uint len = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(pos + 2, 4));
            pos += 6;
            if (len > (uint)(childrenEnd - pos))
                throw new InvalidDataException($"StructuredObject child 0x{id:X4} overflows children section.");
            children.Add(new KontaktChunk(id, data.Slice(pos, (int)len).ToArray()));
            pos += (int)len;
        }

        nextOffset = pos;
        return new StructuredObject
        {
            IsStructured = true,
            Version = version,
            PrivateData = privateData,
            PublicData = publicData,
            Children = children
        };
    }

    private static int ReadI32(ReadOnlySpan<byte> data, ref int pos, string label)
    {
        if (pos + 4 > data.Length)
            throw new InvalidDataException($"Truncated {label}.");
        uint v = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(pos, 4));
        pos += 4;
        if (v > int.MaxValue)
            throw new InvalidDataException($"Invalid {label}: {v}.");
        return (int)v;
    }

    private static byte[] ReadBytes(ReadOnlySpan<byte> data, ref int pos, int len, string label)
    {
        if (len < 0 || pos + len > data.Length)
            throw new InvalidDataException($"Truncated {label}: declared {len}, available {data.Length - pos}.");
        var arr = data.Slice(pos, len).ToArray();
        pos += len;
        return arr;
    }
}

public static class KontaktChunkReader
{
    public static List<KontaktChunk> ReadAll(ReadOnlySpan<byte> data)
    {
        var chunks = new List<KontaktChunk>();
        int pos = 0;
        while (pos < data.Length)
        {
            if (data.Length - pos < 6)
                break;

            ushort id = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(pos, 2));
            uint len = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(pos + 2, 4));
            pos += 6;
            if (len > (uint)(data.Length - pos))
                throw new InvalidDataException($"Chunk 0x{id:X4} length {len} exceeds remaining {data.Length - pos} bytes.");

            chunks.Add(new KontaktChunk(id, data.Slice(pos, (int)len).ToArray()));
            pos += (int)len;
        }

        return chunks;
    }

    public static string ReadUtf16LenString(ReadOnlySpan<byte> data, ref int pos)
    {
        if (pos + 4 > data.Length)
            throw new InvalidDataException("Truncated UTF-16 string length.");
        int charCount = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(pos, 4));
        pos += 4;
        if (charCount < 0)
            throw new InvalidDataException($"Invalid UTF-16 string length: {charCount}.");
        int byteCount = charCount * 2;
        if (pos + byteCount > data.Length)
            throw new InvalidDataException($"Truncated UTF-16 string ({byteCount} bytes).");
        string s = Encoding.Unicode.GetString(data.Slice(pos, byteCount));
        pos += byteCount;
        return s;
    }
}
