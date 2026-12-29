using KLT.Application.Nki.Preview;

namespace KLT.Application.Nki;

/// <summary>
/// Extended analysis report for a Kontakt instrument (.nki / .nkm).
/// </summary>
public sealed class NkiAnalysisReport
{
    public string NkiPath { get; init; } = string.Empty;
    public string LibraryRoot { get; init; } = string.Empty;
    public string ProgramName { get; init; } = string.Empty;
    public string ContainerType { get; init; } = string.Empty;
    public bool IsEncrypted { get; init; }
    public bool IsMonolith { get; init; }
    public string? AuthoringVersion { get; init; }

    public int ReferencedSampleCount { get; init; }
    public int ResolvedSampleCount { get; init; }
    public int MissingSampleCount { get; init; }

    public long InstrumentSizeBytes { get; init; }
    public long SamplesSizeBytes { get; init; }
    public long TotalSizeBytes => InstrumentSizeBytes + SamplesSizeBytes;

    public int NkrCount { get; init; }
    public int NicntCount { get; init; }

    public List<string> MissingSamples { get; init; } = [];
    public string? ErrorMessage { get; init; }
    public bool IsSuccess => string.IsNullOrEmpty(ErrorMessage);

    public string FormattedInstrumentSize => FormatBytes(InstrumentSizeBytes);
    public string FormattedSamplesSize => FormatBytes(SamplesSizeBytes);
    public string FormattedTotalSize => FormatBytes(TotalSizeBytes);

    public static string FormatBytes(long bytes)
    {
        if (bytes < 0) bytes = 0;
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        int unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return unit == 0 ? $"{bytes} {units[unit]}" : $"{value:F2} {units[unit]}";
    }
}

/// <summary>
/// Performs extended dependency and disk footprint analysis for a Kontakt instrument (.nki / .nkm)
/// without modifying any file on disk.
/// </summary>
public static class NkiAnalyzerService
{
    public static Task<NkiAnalysisReport> AnalyzeAsync(
        string nkiPath,
        NkiKeyProvider? keyProvider = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() => Analyze(nkiPath, keyProvider, cancellationToken), cancellationToken);
    }

    public static NkiAnalysisReport Analyze(
        string nkiPath,
        NkiKeyProvider? keyProvider = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(nkiPath) || !File.Exists(nkiPath))
        {
            return new NkiAnalysisReport
            {
                NkiPath = nkiPath,
                ErrorMessage = "Instrument file not found."
            };
        }

        long instrumentSize = 0;
        try { instrumentSize = new FileInfo(nkiPath).Length; } catch { }

        try
        {
            var keys = keyProvider ?? NkiKeyProvider.CreateDefault(nkiPath);
            var opened = NksContainerReader.OpenFile(nkiPath, keys);
            var preset = NkiZoneExtractor.Extract(opened, nkiPath);

            using var resolver = new NkiSampleResolver(nkiPath, opened.MonolithTable, keys);
            string libRoot = resolver.LibraryRoot;

            int nkrCount = CountFilesSafe(libRoot, "*.nkr");
            int nicntCount = CountFilesSafe(libRoot, "*.nicnt");

            // Monolith: samples are already embedded inside the .nki file.
            if (opened.MonolithTable != null)
            {
                int embeddedCount = preset.SampleFilenames.Count > 0
                    ? preset.SampleFilenames.Count
                    : opened.MonolithTable.Items.Count(i => !i.Filename.EndsWith(".nki", StringComparison.OrdinalIgnoreCase) &&
                                                            !i.Filename.EndsWith(".nkm", StringComparison.OrdinalIgnoreCase));

                return new NkiAnalysisReport
                {
                    NkiPath = nkiPath,
                    LibraryRoot = libRoot,
                    ProgramName = preset.ProgramName,
                    ContainerType = opened.ContainerType,
                    IsEncrypted = opened.IsEncrypted,
                    IsMonolith = true,
                    AuthoringVersion = opened.AuthoringVersion,
                    ReferencedSampleCount = embeddedCount,
                    ResolvedSampleCount = embeddedCount,
                    MissingSampleCount = 0,
                    InstrumentSizeBytes = instrumentSize,
                    SamplesSizeBytes = 0, // Already counted in InstrumentSizeBytes
                    NkrCount = nkrCount,
                    NicntCount = nicntCount
                };
            }

            var seenResolved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var missing = new List<string>();
            long samplesBytes = 0;

            var uniqueRefs = preset.SampleFilenames
                .Concat(preset.SpecialFilenames)
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            int resolvedCount = 0;
            foreach (var samplePath in uniqueRefs)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var resolved = resolver.Resolve(samplePath);
                if (resolved == null)
                {
                    missing.Add(samplePath);
                    continue;
                }

                resolvedCount++;
                string dedupeKey = resolved.SourceDescription;
                if (seenResolved.Add(dedupeKey))
                {
                    samplesBytes += resolved.SizeBytes;
                }
            }

            return new NkiAnalysisReport
            {
                NkiPath = nkiPath,
                LibraryRoot = libRoot,
                ProgramName = preset.ProgramName,
                ContainerType = opened.ContainerType,
                IsEncrypted = opened.IsEncrypted,
                IsMonolith = false,
                AuthoringVersion = opened.AuthoringVersion,
                ReferencedSampleCount = uniqueRefs.Count,
                ResolvedSampleCount = resolvedCount,
                MissingSampleCount = missing.Count,
                InstrumentSizeBytes = instrumentSize,
                SamplesSizeBytes = samplesBytes,
                NkrCount = nkrCount,
                NicntCount = nicntCount,
                MissingSamples = missing
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new NkiAnalysisReport
            {
                NkiPath = nkiPath,
                InstrumentSizeBytes = instrumentSize,
                ErrorMessage = ex.Message
            };
        }
    }

    private static int CountFilesSafe(string root, string pattern)
    {
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            return 0;
        try
        {
            return Directory.EnumerateFiles(root, pattern, SearchOption.AllDirectories).Count();
        }
        catch
        {
            return 0;
        }
    }
}
