namespace KLT.Application.Nki;

using System.Text;
using System.Text.RegularExpressions;

public sealed record NkiMetadata
{
    public string FilePath { get; init; } = string.Empty;
    public string? Version { get; init; }
    public string FormattedVersion => string.IsNullOrWhiteSpace(Version) ? "Unknown" : $"Kontakt {Version}";
    public long FileSizeBytes { get; init; }
    public bool IsRecognized { get; init; }
    public string DetectionMethod { get; init; } = string.Empty;
}

/// <summary>
/// Service de scan des instruments Kontakt (.nki / .nkm) pour détecter la version minimale requise.
/// Adapté des travaux de NkiTool / NKXTool.
/// </summary>
public static class NkiInspector
{
    private static readonly Regex VersionPattern =
        new(@"\b\d{1,3}\.\d{1,3}(\.\d{1,5}){0,2}\b", RegexOptions.Compiled);

    private const int ScanLength = 4096;
    private const int PreferredOffsetMin = 300;
    private const int PreferredOffsetMax = 500;

    public static NkiMetadata Inspect(string filePath)
    {
        if (!File.Exists(filePath))
        {
            return new NkiMetadata
            {
                FilePath = filePath,
                IsRecognized = false,
                DetectionMethod = "File not found"
            };
        }

        try
        {
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            return Inspect(fs, filePath);
        }
        catch
        {
            return new NkiMetadata
            {
                FilePath = filePath,
                IsRecognized = false,
                DetectionMethod = "Read error"
            };
        }
    }

    public static NkiMetadata Inspect(Stream stream, string filePath = "")
    {
        long fileLength = stream.Length;
        int limit = (int)Math.Min(ScanLength, fileLength);
        byte[] buffer = new byte[limit];

        long originalPos = stream.CanSeek ? stream.Position : 0;
        if (stream.CanSeek) stream.Seek(0, SeekOrigin.Begin);
        int read = stream.Read(buffer, 0, limit);
        if (stream.CanSeek) stream.Seek(originalPos, SeekOrigin.Begin);

        if (read < 32)
        {
            return new NkiMetadata
            {
                FilePath = filePath,
                FileSizeBytes = fileLength,
                IsRecognized = false,
                DetectionMethod = "File too small"
            };
        }

        var candidates = ScanUtf16Le(buffer, read);
        (long Offset, string Value)? best = null;

        foreach (var c in candidates)
        {
            if (c.Offset >= PreferredOffsetMin && c.Offset <= PreferredOffsetMax)
            {
                best = c;
                break;
            }
        }

        best ??= (candidates.Count > 0 ? candidates[0] : null);

        if (best.HasValue)
        {
            return new NkiMetadata
            {
                FilePath = filePath,
                Version = best.Value.Value,
                FileSizeBytes = fileLength,
                IsRecognized = true,
                DetectionMethod = $"Header UTF-16LE @ offset {best.Value.Offset}"
            };
        }

        // Repli : scan ASCII
        var asciiCandidates = ScanAscii(buffer, read);
        if (asciiCandidates.Count > 0)
        {
            return new NkiMetadata
            {
                FilePath = filePath,
                Version = asciiCandidates[0].Value,
                FileSizeBytes = fileLength,
                IsRecognized = true,
                DetectionMethod = $"Header ASCII @ offset {asciiCandidates[0].Offset}"
            };
        }

        return new NkiMetadata
        {
            FilePath = filePath,
            FileSizeBytes = fileLength,
            IsRecognized = false,
            DetectionMethod = "No version string matched"
        };
    }

    private static List<(long Offset, string Value)> ScanUtf16Le(byte[] data, int limit)
    {
        var hits = new List<(long Offset, string Value)>();
        var sb = new StringBuilder();
        long start = 0;
        int i = 0;

        while (i + 1 < limit)
        {
            char c = (char)(data[i] | (data[i + 1] << 8));
            bool printable = (c >= 32 && c < 127);

            if (printable)
            {
                if (sb.Length == 0) start = i;
                sb.Append(c);
                i += 2;
            }
            else
            {
                // Slide one byte at a time: the version string is not guaranteed to start on an
                // even offset in the header, so fixing the alignment would miss it entirely.
                FlushVersionMatches(sb, start, hits);
                sb.Clear();
                i += 1;
            }
        }

        FlushVersionMatches(sb, start, hits);
        return hits;
    }

    private static List<(long Offset, string Value)> ScanAscii(byte[] data, int limit)
    {
        var hits = new List<(long Offset, string Value)>();
        var sb = new StringBuilder();
        long start = 0;

        for (int i = 0; i < limit; i++)
        {
            byte b = data[i];
            bool printable = (b >= 32 && b < 127);

            if (printable)
            {
                if (sb.Length == 0) start = i;
                sb.Append((char)b);
            }
            else
            {
                FlushVersionMatches(sb, start, hits);
                sb.Clear();
            }
        }

        FlushVersionMatches(sb, start, hits);
        return hits;
    }

    private static void FlushVersionMatches(StringBuilder sb, long start, List<(long Offset, string Value)> hits)
    {
        if (sb.Length < 3) return;
        string text = sb.ToString();
        foreach (Match match in VersionPattern.Matches(text))
        {
            hits.Add((start + match.Index, match.Value));
        }
    }
}
