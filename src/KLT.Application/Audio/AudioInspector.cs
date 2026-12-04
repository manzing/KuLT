namespace KLT.Application.Audio;

using System.Buffers.Binary;
using System.Text;
using ConNCW.Core.Signatures;

public static class AudioInspector
{
    private static readonly Lazy<SignatureStore?> _signatureStore = new(() =>
    {
        try
        {
            string baseDir = AppContext.BaseDirectory;
            string[] probes =
            [
                Path.Combine(baseDir, "signatures.json"),
                Path.Combine(baseDir, "Signatures", "signatures.json"),
                @"D:\Docs\GitHub\conNCW-NG\src\ConNCW.Core\Signatures\signatures.json"
            ];

            foreach (var p in probes)
            {
                if (File.Exists(p))
                    return new SignatureStore(p);
            }
            return null;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine($"InspectWavStream error: {ex}");
            return null;
        }
    });

    public static AudioMetadata? InspectFile(string filePath)
    {
        if (!File.Exists(filePath)) return null;

        string ext = Path.GetExtension(filePath).ToLowerInvariant();
        try
        {
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            return InspectStream(fs, ext);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine($"InspectWavStream error: {ex}");
            return null;
        }
    }

    public static AudioMetadata? InspectStream(Stream stream, string extension)
    {
        extension = extension.TrimStart('.').ToLowerInvariant();
        return extension switch
        {
            "ncw" => InspectNcwStream(stream),
            "wav" => InspectWavStream(stream),
            _ => null
        };
    }

    public static AudioMetadata? InspectNcwStream(Stream stream)
    {
        if (stream.Length < 120) return null;

        long pos = stream.CanSeek ? stream.Position : 0;
        if (stream.CanSeek) stream.Seek(0, SeekOrigin.Begin);

        byte[] header = new byte[120];
        int read = stream.Read(header, 0, 120);
        if (stream.CanSeek) stream.Seek(pos, SeekOrigin.Begin);

        if (read < 120) return null;

        byte[] rawSig = new byte[8];
        Array.Copy(header, 0, rawSig, 0, 8);
        string sigHex = Convert.ToHexString(rawSig);

        ushort channels = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(8, 2));
        ushort bits = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(10, 2));
        uint sampleRate = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(12, 4));
        uint numSamples = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(16, 4));

        string? sigLabel = null;
        try
        {
            var store = _signatureStore.Value;
            if (store != null)
            {
                var entry = store.Match(rawSig);
                sigLabel = entry?.Label;
            }
        }
        catch { }

        double durationSec = sampleRate > 0 ? (double)numSamples / sampleRate : 0;

        return new AudioMetadata
        {
            Format = "NCW (Native Instruments)",
            Channels = channels,
            BitsPerSample = bits,
            SampleRate = sampleRate,
            TotalSamples = numSamples,
            Duration = TimeSpan.FromSeconds(durationSec),
            SignatureLabel = sigLabel,
            RawSignatureHex = sigHex
        };
    }

    public static AudioMetadata? InspectWavStream(Stream stream)
    {
        if (stream.Length < 44) return null;

        long pos = stream.CanSeek ? stream.Position : 0;
        if (stream.CanSeek) stream.Seek(0, SeekOrigin.Begin);

        using var reader = new BinaryReader(stream, Encoding.ASCII, leaveOpen: true);

        try
        {
            // RIFF header
            string riff = Encoding.ASCII.GetString(reader.ReadBytes(4));
            if (riff != "RIFF") return null;

            reader.ReadUInt32(); // riff size
            string wave = Encoding.ASCII.GetString(reader.ReadBytes(4));
            if (wave != "WAVE") return null;

            ushort formatTag = 0;
            ushort channels = 0;
            uint sampleRate = 0;
            ushort bitsPerSample = 0;
            uint dataSize = 0;

            // Chunks parser
            while (reader.BaseStream.Position + 8 <= reader.BaseStream.Length)
            {
                string chunkId = Encoding.ASCII.GetString(reader.ReadBytes(4));
                uint chunkSize = reader.ReadUInt32();

                if (chunkId == "fmt ")
                {
                    if (chunkSize < 16) return null;

                    formatTag = reader.ReadUInt16();
                    channels = reader.ReadUInt16();
                    sampleRate = reader.ReadUInt32();
                    reader.ReadUInt32(); // byte rate
                    reader.ReadUInt16(); // block align
                    bitsPerSample = reader.ReadUInt16();

                    // Extensible headers carry extra bytes after the 16 standard ones, and RIFF
                    // chunks are word aligned: an odd size is followed by a single pad byte.
                    long skip = (long)chunkSize - 16 + (chunkSize % 2);
                    if (skip > 0)
                    {
                        if (reader.BaseStream.Position + skip > reader.BaseStream.Length) return null;
                        reader.BaseStream.Seek(skip, SeekOrigin.Current);
                    }
                }
                else if (chunkId == "data")
                {
                    dataSize = chunkSize;
                    break;
                }
                else
                {
                    long skip = chunkSize + (chunkSize % 2);
                    if (reader.BaseStream.Position + skip > reader.BaseStream.Length) break;
                    reader.BaseStream.Seek(skip, SeekOrigin.Current);
                }
            }

            if (sampleRate == 0 || channels == 0 || bitsPerSample == 0)
                return null;

            int bytesPerSample = bitsPerSample / 8;
            ulong totalSamples = (bytesPerSample > 0 && channels > 0)
                ? dataSize / (ulong)(bytesPerSample * channels)
                : 0;

            double durationSec = sampleRate > 0 ? (double)totalSamples / sampleRate : 0;
            string formatName = formatTag switch
            {
                1 => "WAV (PCM)",
                3 => "WAV (IEEE Float)",
                0xFFFE => "WAV (Extensible)",
                _ => $"WAV (Tag {formatTag})"
            };

            return new AudioMetadata
            {
                Format = formatName,
                Channels = channels,
                BitsPerSample = bitsPerSample,
                SampleRate = sampleRate,
                TotalSamples = totalSamples,
                Duration = TimeSpan.FromSeconds(durationSec)
            };
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine($"InspectWavStream error: {ex}");
            return null;
        }
        finally
        {
            if (stream.CanSeek) stream.Seek(pos, SeekOrigin.Begin);
        }
    }
}
