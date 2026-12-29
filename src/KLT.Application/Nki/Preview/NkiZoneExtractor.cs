using System.Buffers.Binary;

namespace KLT.Application.Nki.Preview;

/// <summary>
/// Extracts Program (0x28), GroupList (0x33), ZoneList (0x34), FilenameTable (0x4B / 0x3D)
/// and loops (0x39) from a raw Kontakt chunk stream.
/// </summary>
public static class NkiZoneExtractor
{
    private const ushort ChunkBankMulti = 0x03;
    private const ushort ChunkProgram = 0x28;
    private const ushort ChunkProgramContainer = 0x29;
    private const ushort ChunkGroupList = 0x33;
    private const ushort ChunkZoneList = 0x34;
    private const ushort ChunkProgramList = 0x36;
    private const ushort ChunkSlotList = 0x37;
    private const ushort ChunkStartCriteriaList = 0x38;
    private const ushort ChunkLoopArray = 0x39;
    private const ushort ChunkFilenameTableV2 = 0x4B;
    private const ushort ChunkFilenameTableLegacy = 0x3D;
    private const ushort ChunkStartCriteria = 0x0F;

    public static NkiPresetInfo Extract(NksContainerReader.OpenedPreset opened, string sourcePath)
    {
        var topChunks = KontaktChunkReader.ReadAll(opened.ChunkStream);
        var programs = LocatePrograms(topChunks);

        var (filenames, specialFilenames) = TryExtractFilenames(topChunks);
        foreach (var prog in programs)
        {
            if (filenames.Count > 0 && specialFilenames.Count > 0) break;
            var (pf, ps) = TryExtractFilenames(prog.Children);
            if (filenames.Count == 0 && pf.Count > 0) filenames = pf;
            if (specialFilenames.Count == 0 && ps.Count > 0) specialFilenames = ps;
        }

        string programName = string.Empty;
        int progLoKey = 0, progHiKey = 127, progLoVel = 1, progHiVel = 127;
        var groups = new List<NkiGroup>();
        var zones = new List<NkiZone>();

        foreach (var program in programs)
        {
            if (string.IsNullOrEmpty(programName))
                TryParseProgramHeader(program.PublicData, out programName, out progLoKey, out progHiKey, out progLoVel, out progHiVel);

            int groupOffset = groups.Count;
            var groupListChunk = program.FindFirst(ChunkGroupList);
            if (groupListChunk != null)
            {
                var pGroups = ParseGroups(groupListChunk.Value.Data);
                for (int i = 0; i < pGroups.Count; i++)
                {
                    var g = pGroups[i];
                    groups.Add(new NkiGroup
                    {
                        Index = groupOffset + i,
                        Name = g.Name,
                        Volume = g.Volume,
                        Pan = g.Pan,
                        Tune = g.Tune,
                        Muted = g.Muted,
                        ReleaseTrigger = g.ReleaseTrigger,
                        HasConditionalStartCriteria = g.HasConditionalStartCriteria,
                        StartCriteriaSummary = g.StartCriteriaSummary
                    });
                }
            }

            var zoneListChunk = program.FindFirst(ChunkZoneList);
            if (zoneListChunk != null)
            {
                var pZones = ParseZones(zoneListChunk.Value.Data, filenames);
                foreach (var z in pZones)
                {
                    zones.Add(new NkiZone
                    {
                        Index = zones.Count,
                        GroupIndex = z.GroupIndex + groupOffset,
                        LowKey = z.LowKey,
                        HighKey = z.HighKey,
                        RootKey = z.RootKey,
                        LowVelocity = z.LowVelocity,
                        HighVelocity = z.HighVelocity,
                        SampleStart = z.SampleStart,
                        SampleEndFromEnd = z.SampleEndFromEnd,
                        Volume = z.Volume,
                        Pan = z.Pan,
                        Tune = z.Tune,
                        SamplePresent = z.SamplePresent,
                        FilenameId = z.FilenameId,
                        SamplePath = z.SamplePath,
                        SampleRate = z.SampleRate,
                        NumChannels = z.NumChannels,
                        NumFrames = z.NumFrames,
                        Loops = z.Loops,
                        IsOneShot = z.IsOneShot
                    });
                }
            }
        }

        return new NkiPresetInfo
        {
            SourcePath = sourcePath,
            ContainerType = opened.ContainerType,
            IsEncrypted = opened.IsEncrypted,
            AuthoringVersion = opened.AuthoringVersion,
            ProgramName = string.IsNullOrWhiteSpace(programName)
                ? Path.GetFileNameWithoutExtension(sourcePath)
                : programName,
            ProgramLowKey = progLoKey,
            ProgramHighKey = progHiKey,
            ProgramLowVel = progLoVel,
            ProgramHighVel = progHiVel,
            Groups = groups,
            Zones = zones,
            SampleFilenames = filenames,
            SpecialFilenames = specialFilenames,
            MonolithTable = opened.MonolithTable
        };
    }

    private static List<StructuredObject> LocatePrograms(List<KontaktChunk> topChunks)
    {
        var programs = new List<StructuredObject>();
        foreach (var ch in topChunks)
        {
            if (ch.Id == ChunkProgram)
            {
                try { programs.Add(StructuredObject.Read(ch.Data)); } catch { }
            }
            else if (ch.Id == ChunkProgramContainer)
            {
                ExtractProgramsFromContainer(ch.Data, programs);
            }
            else if (ch.Id == ChunkBankMulti)
            {
                try
                {
                    var bank = StructuredObject.Read(ch.Data);
                    var slotList = bank.FindFirst(ChunkSlotList);
                    if (slotList != null)
                        ExtractProgramsFromSlotList(slotList.Value.Data, programs);
                }
                catch { }
            }
        }
        return programs;
    }

    private static void ExtractProgramsFromSlotList(byte[] data, List<StructuredObject> programs)
    {
        if (data.Length < 8) return;
        int pos = 8;
        for (int i = 0; i < 64; i++)
        {
            if (((data[i >> 3] >> (i & 7)) & 1) == 0)
                continue;
            if (pos + 6 > data.Length)
                break;

            ushort id = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pos, 2));
            uint len = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos + 2, 4));
            pos += 6;
            if (len > (uint)(data.Length - pos))
                break;

            var payload = data.AsSpan(pos, (int)len);
            pos += (int)len;

            if (id == ChunkProgramContainer)
                ExtractProgramsFromContainer(payload, programs);
            else if (id == ChunkProgram)
            {
                try { programs.Add(StructuredObject.Read(payload)); } catch { }
            }
        }
    }

    private static void ExtractProgramsFromContainer(ReadOnlySpan<byte> data, List<StructuredObject> programs)
    {
        try
        {
            var pc = StructuredObject.Read(data);
            var direct = pc.FindFirst(ChunkProgram);
            if (direct != null)
            {
                programs.Add(StructuredObject.Read(direct.Value.Data));
                return;
            }

            var progList = pc.FindFirst(ChunkProgramList);
            if (progList == null || progList.Value.Data.Length < 2)
                return;

            var pl = progList.Value.Data;
            short count = BinaryPrimitives.ReadInt16LittleEndian(pl.AsSpan(0, 2));
            int pos = 2;
            for (int i = 0; i < count && pos + 5 <= pl.Length; i++)
            {
                pos += 2;
                var prog = StructuredObject.ReadAt(pl, pos, out int nextPos);
                programs.Add(prog);
                pos = nextPos;
            }
        }
        catch { }
    }

    private static void TryParseProgramHeader(
        byte[] publicData,
        out string name,
        out int loKey,
        out int hiKey,
        out int loVel,
        out int hiVel)
    {
        name = string.Empty;
        loKey = 0;
        hiKey = 127;
        loVel = 1;
        hiVel = 127;
        try
        {
            int pos = 0;
            name = KontaktChunkReader.ReadUtf16LenString(publicData, ref pos);
        }
        catch
        {
        }
    }

    private static List<NkiGroup> ParseGroups(byte[] chunkData)
    {
        var groups = new List<NkiGroup>();
        if (chunkData.Length < 4) return groups;

        int pos = 0;
        uint count = BinaryPrimitives.ReadUInt32LittleEndian(chunkData.AsSpan(pos, 4));
        pos += 4;
        if (count > 100_000) return groups;

        for (uint i = 0; i < count; i++)
        {
            if (pos + 3 > chunkData.Length) break;

            try
            {
                var obj = StructuredObject.ReadAt(chunkData, pos, out int nextPos);
                pos = nextPos;

                string name = string.Empty;
                float vol = 1f, pan = 0f, tune = 1f;
                bool muted = false, releaseTrig = false;

                int p = 0;
                if (obj.PublicData.Length >= 4)
                    name = KontaktChunkReader.ReadUtf16LenString(obj.PublicData, ref p);
                if (p + 12 <= obj.PublicData.Length)
                {
                    vol = BinaryPrimitives.ReadSingleLittleEndian(obj.PublicData.AsSpan(p, 4)); p += 4;
                    pan = BinaryPrimitives.ReadSingleLittleEndian(obj.PublicData.AsSpan(p, 4)); p += 4;
                    tune = BinaryPrimitives.ReadSingleLittleEndian(obj.PublicData.AsSpan(p, 4)); p += 4;
                }
                if (p + 2 <= obj.PublicData.Length)
                {
                    releaseTrig = obj.PublicData[p + 1] != 0;
                }

                bool hasConditional = false;
                string summary = "Always";
                var scList = obj.FindFirst(ChunkStartCriteriaList);
                if (scList != null)
                {
                    (hasConditional, summary) = ParseStartCriteriaSummary(scList.Value.Data);
                }

                groups.Add(new NkiGroup
                {
                    Index = (int)i,
                    Name = name,
                    Volume = float.IsFinite(vol) ? vol : 1f,
                    Pan = float.IsFinite(pan) ? Math.Clamp(pan, -1f, 1f) : 0f,
                    Tune = float.IsFinite(tune) && tune > 0 ? tune : 1f,
                    Muted = muted,
                    ReleaseTrigger = releaseTrig,
                    HasConditionalStartCriteria = hasConditional,
                    StartCriteriaSummary = summary
                });
            }
            catch
            {
                break;
            }
        }

        return groups;
    }

    private static (bool HasConditional, string Summary) ParseStartCriteriaSummary(byte[] data)
    {
        try
        {
            if (data.Length < 4) return (false, "Always");
            int pos = 0;
            uint count = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos, 4));
            pos += 4;
            if (count == 0 || count > 64) return (false, "Always");

            bool conditional = false;
            var parts = new List<string>();
            for (uint i = 0; i < count && pos + 6 <= data.Length; i++)
            {
                ushort id = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pos, 2));
                uint len = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos + 2, 4));
                pos += 6;
                if (len > (uint)(data.Length - pos)) break;
                var body = data.AsSpan(pos, (int)len);
                pos += (int)len;

                if (id != ChunkStartCriteria) continue;
                var obj = StructuredObject.Read(body);
                if (obj.PublicData.Length < 18) continue;

                int mode = BinaryPrimitives.ReadInt32LittleEndian(obj.PublicData.AsSpan(0, 4));
                short keyMin = BinaryPrimitives.ReadInt16LittleEndian(obj.PublicData.AsSpan(8, 2));
                short keyMax = BinaryPrimitives.ReadInt16LittleEndian(obj.PublicData.AsSpan(10, 2));
                short cc = BinaryPrimitives.ReadInt16LittleEndian(obj.PublicData.AsSpan(12, 2));
                if (mode is 1 or 2)
                {
                    conditional = true;
                    parts.Add(mode == 1 ? $"KeySwitch({keyMin}-{keyMax})" : $"CC{cc}");
                }
                else if (mode == 3) parts.Add("RR");
                else if (mode == 4) parts.Add("Rand");
            }

            return (conditional, parts.Count == 0 ? "Always" : string.Join("+", parts));
        }
        catch
        {
            return (false, "Always");
        }
    }

    private static List<NkiZone> ParseZones(byte[] chunkData, List<string> filenames)
    {
        var zones = new List<NkiZone>();
        if (chunkData.Length < 4) return zones;

        int pos = 0;
        uint count = BinaryPrimitives.ReadUInt32LittleEndian(chunkData.AsSpan(pos, 4));
        pos += 4;
        if (count > 500_000) return zones;

        for (uint i = 0; i < count; i++)
        {
            if (pos + 7 > chunkData.Length) break;
            uint groupId = BinaryPrimitives.ReadUInt32LittleEndian(chunkData.AsSpan(pos, 4));
            pos += 4;

            try
            {
                var obj = StructuredObject.ReadAt(chunkData, pos, out int nextPos);
                pos = nextPos;
                var zone = ParseSingleZone((int)i, (int)groupId, obj, filenames);
                if (zone != null)
                    zones.Add(zone);
            }
            catch
            {
                break;
            }
        }

        return zones;
    }

    private static NkiZone? ParseSingleZone(int zoneIndex, int groupIndex, StructuredObject obj, List<string> filenames)
    {
        var pub = obj.PublicData.AsSpan();
        if (pub.Length < 42)
            return null;

        int p = 0;
        int sampleStart = ReadI32(pub, ref p);
        int sampleEndFromEnd = ReadI32(pub, ref p);
        _ = ReadI32(pub, ref p);
        short lowVel = ReadI16(pub, ref p);
        short highVel = ReadI16(pub, ref p);
        short lowKey = ReadI16(pub, ref p);
        short highKey = ReadI16(pub, ref p);
        _ = ReadI16(pub, ref p);
        _ = ReadI16(pub, ref p);
        _ = ReadI16(pub, ref p);
        _ = ReadI16(pub, ref p);
        short rootKey = ReadI16(pub, ref p);
        float zoneVol = ReadF32(pub, ref p);
        float zonePan = ReadF32(pub, ref p);
        float zoneTune = ReadF32(pub, ref p);

        bool samplePresent = true;
        if (obj.Version >= 0x9A)
        {
            if (p + 6 > pub.Length) return null;
            samplePresent = pub[p + 1] != 0;
            p += 6;
        }

        int filenameId = -1;
        int sampleRate = 44100;
        int numChannels = 1;
        int numFrames = 0;
        if (samplePresent && p + 17 <= pub.Length)
        {
            filenameId = ReadI32(pub, ref p);
            _ = ReadI32(pub, ref p);
            sampleRate = ReadI32(pub, ref p);
            numChannels = pub[p++];
            numFrames = ReadI32(pub, ref p);
        }

        string? samplePath = null;
        if (samplePresent && filenameId >= 0 && filenameId < filenames.Count)
            samplePath = filenames[filenameId];

        var loops = new List<NkiLoop>();
        bool isOneShot = false;
        var loopChunk = obj.FindFirst(ChunkLoopArray);
        if (loopChunk != null)
            loops = ParseLoops(loopChunk.Value.Data, out isOneShot);

        return new NkiZone
        {
            Index = zoneIndex,
            GroupIndex = groupIndex,
            LowKey = lowKey,
            HighKey = highKey,
            RootKey = rootKey,
            LowVelocity = lowVel,
            HighVelocity = highVel,
            SampleStart = Math.Max(0, sampleStart),
            SampleEndFromEnd = Math.Abs(sampleEndFromEnd),
            Volume = float.IsFinite(zoneVol) && zoneVol >= 0f ? zoneVol : 1f,
            Pan = float.IsFinite(zonePan) ? Math.Clamp(zonePan, -1f, 1f) : 0f,
            Tune = float.IsFinite(zoneTune) && zoneTune > 0f ? zoneTune : 1f,
            SamplePresent = samplePresent,
            FilenameId = filenameId,
            SamplePath = samplePath,
            SampleRate = sampleRate > 0 ? sampleRate : 44100,
            NumChannels = Math.Max(1, numChannels),
            NumFrames = Math.Max(0, numFrames),
            Loops = loops,
            IsOneShot = isOneShot
        };
    }

    private static List<NkiLoop> ParseLoops(byte[] data, out bool isOneShot)
    {
        var loops = new List<NkiLoop>();
        isOneShot = false;
        try
        {
            if (data.Length < 4) return loops;
            int pos = 0;

            if (data[0] == 0 && data.Length >= 7)
            {
                ushort ver = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(1, 2));
                if (ver is >= 0x50 and <= 0x80)
                {
                    pos = 3;
                    uint c = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos, 4));
                    pos += 4;
                    ReadLoopEntries(data, ref pos, Math.Min(c, 8), loops, ref isOneShot);
                    return loops;
                }
            }

            if (data[0] == 1 && data.Length >= 15)
            {
                var obj = StructuredObject.Read(data);
                foreach (var ch in obj.Children)
                {
                    if (ch.Id == 0x05 && ch.Data.Length >= 24)
                    {
                        var l = ReadSingleLoop(ch.Data.AsSpan(3));
                        if (l != null)
                        {
                            if (l.Mode == 3) isOneShot = true;
                            else if (l.Mode is 1 or 2) loops.Add(l);
                        }
                    }
                }
                return loops;
            }
        }
        catch
        {
        }
        return loops;
    }

    private static void ReadLoopEntries(byte[] data, ref int pos, uint count, List<NkiLoop> loops, ref bool isOneShot)
    {
        for (uint i = 0; i < count; i++)
        {
            if (pos + 25 <= data.Length)
            {
                var l = ReadSingleLoop(data.AsSpan(pos, 25));
                pos += 25;
                if (l != null)
                {
                    if (l.Mode == 3) isOneShot = true;
                    else if (l.Mode is 1 or 2 && l.Length > 0 && l.Start >= 0) loops.Add(l);
                }
            }
        }
    }

    private static NkiLoop? ReadSingleLoop(ReadOnlySpan<byte> s)
    {
        if (s.Length < 25) return null;
        int mode = BinaryPrimitives.ReadInt32LittleEndian(s.Slice(0, 4));
        int start = BinaryPrimitives.ReadInt32LittleEndian(s.Slice(4, 4));
        int len = BinaryPrimitives.ReadInt32LittleEndian(s.Slice(8, 4));
        int count = BinaryPrimitives.ReadInt32LittleEndian(s.Slice(12, 4));
        bool alt = s[16] != 0;
        int xfade = BinaryPrimitives.ReadInt32LittleEndian(s.Slice(21, 4));
        if (mode is < 0 or > 4) return null;
        return new NkiLoop { Mode = mode, Start = start, Length = len, Count = count, Alternating = alt, CrossfadeLength = Math.Max(0, xfade) };
    }

    private static (List<string> Samples, List<string> SpecialFiles) TryExtractFilenames(List<KontaktChunk> chunks)
    {
        foreach (var ch in chunks)
        {
            if (ch.Id == ChunkFilenameTableV2)
            {
                var parsed = TryParseFilenameTableV2(ch.Data);
                if (parsed.Samples.Count > 0 || parsed.SpecialFiles.Count > 0) return parsed;
            }
        }
        foreach (var ch in chunks)
        {
            if (ch.Id == ChunkFilenameTableLegacy)
            {
                var parsed = TryParseFilenameTableLegacy(ch.Data);
                if (parsed.Count > 0) return (parsed, []);
            }
        }
        return ([], []);
    }

    private static (List<string> Samples, List<string> SpecialFiles) TryParseFilenameTableV2(byte[] data)
    {
        var samples = new List<string>();
        var specialFiles = new List<string>();
        try
        {
            if (data.Length < 6) return (samples, specialFiles);
            int pos = 0;
            ushort version = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pos, 2));
            pos += 2;

            if (version == 1)
            {
                specialFiles = ReadFilenameList(data, ref pos);
                samples = ReadFilenameList(data, ref pos);
                return (samples, specialFiles);
            }

            if (version == 3)
            {
                uint count = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos, 4));
                pos += 4;
                if (count > 500_000) return (samples, specialFiles);
                samples.Capacity = Math.Min((int)count, 100_000);
                for (uint i = 0; i < count; i++)
                {
                    if (pos + 8 > data.Length) break;
                    pos += 8;
                    samples.Add(ReadBFileName(data, ref pos));
                    if (pos + 20 > data.Length) break;
                    pos += 20;
                }
                return (samples, specialFiles);
            }

            if (version != 2) return (samples, specialFiles);

            specialFiles = ReadFilenameList(data, ref pos);
            samples = ReadFilenameList(data, ref pos);

            // V2 trailing section: after 12 bytes per sample (flags/size/timestamp),
            // Kontakt stores a 3rd BFileName list with auxiliary references (e.g. convolution/mute IR .ncw inside .nkx).
            long afterMeta = pos + (long)samples.Count * 12;
            if (afterMeta + 4 <= data.Length)
            {
                int extraPos = (int)afterMeta;
                try
                {
                    var trailing = ReadFilenameList(data, ref extraPos);
                    foreach (var entry in trailing)
                    {
                        if (string.IsNullOrWhiteSpace(entry))
                            continue;
                        string ext = Path.GetExtension(entry);
                        // Keep audio files (.ncw/.wav/.aif/.aiff) and ignore self-references (.nki/.nkr/.png)
                        if (ext.Equals(".ncw", StringComparison.OrdinalIgnoreCase) ||
                            ext.Equals(".wav", StringComparison.OrdinalIgnoreCase) ||
                            ext.Equals(".aif", StringComparison.OrdinalIgnoreCase) ||
                            ext.Equals(".aiff", StringComparison.OrdinalIgnoreCase))
                        {
                            specialFiles.Add(entry);
                        }
                    }
                }
                catch
                {
                    // Trailing metadata layout may vary on older patches; ignore safely.
                }
            }
        }
        catch
        {
            return ([], []);
        }
        return (samples, specialFiles);
    }

    private static List<string> TryParseFilenameTableLegacy(byte[] data)
    {
        try
        {
            int pos = 0;
            return ReadFilenameList(data, ref pos);
        }
        catch
        {
            return [];
        }
    }

    private static List<string> ReadFilenameList(byte[] data, ref int pos)
    {
        var list = new List<string>();
        if (pos + 4 > data.Length)
            throw new InvalidDataException("Truncated filename count.");
        uint count = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos, 4));
        pos += 4;
        if (count > 500_000)
            throw new InvalidDataException($"Invalid filename count: {count}.");

        for (uint i = 0; i < count; i++)
        {
            list.Add(ReadBFileName(data, ref pos));
        }
        return list;
    }

    private static string ReadBFileName(byte[] data, ref int pos)
    {
        if (pos + 4 > data.Length)
            throw new InvalidDataException("Truncated BFileName segment count.");
        int segCount = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(pos, 4));
        pos += 4;
        if (segCount < 0 || segCount > 512)
            throw new InvalidDataException($"Invalid BFileName segment count: {segCount}.");

        var parts = new List<string>(segCount);
        for (int i = 0; i < segCount; i++)
        {
            if (pos >= data.Length)
                throw new InvalidDataException("Truncated BFileName segment kind.");
            byte kind = data[pos++];
            switch (kind)
            {
                case 1 or 2 or 4 or 5 or 8 or 9:
                    string text = KontaktChunkReader.ReadUtf16LenString(data, ref pos);
                    if (!string.IsNullOrEmpty(text))
                        parts.Add(text);
                    break;
                case 3 or 6 or 11:
                    break;
                default:
                    throw new InvalidDataException($"Unsupported BFileName segment kind: {kind}.");
            }
        }

        return string.Join("/", parts);
    }

    private static int ReadI32(ReadOnlySpan<byte> s, ref int p)
    {
        int v = BinaryPrimitives.ReadInt32LittleEndian(s.Slice(p, 4));
        p += 4;
        return v;
    }

    private static short ReadI16(ReadOnlySpan<byte> s, ref int p)
    {
        short v = BinaryPrimitives.ReadInt16LittleEndian(s.Slice(p, 2));
        p += 2;
        return v;
    }

    private static float ReadF32(ReadOnlySpan<byte> s, ref int p)
    {
        float v = BinaryPrimitives.ReadSingleLittleEndian(s.Slice(p, 4));
        p += 4;
        return v;
    }
}
