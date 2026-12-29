using System.Diagnostics;
using KLT.Application.Audio;
using KLT.Application.Common;
using KLT.Application.Extraction;
using KLT.Application.Nki.Preview;
using KLT.Application.Tasks;
using NKXTool.Core.Common;
using NKXTool.Core.Containers.Nkx;

namespace KLT.Application.Nki;

public sealed class NkiExportOptions
{
    public string DestinationFolder { get; set; } = string.Empty;

    /// <summary>
    /// Automatically creates a subfolder named after the source library inside DestinationFolder.
    /// </summary>
    public bool CreateLibrarySubfolder { get; set; } = true;

    /// <summary>
    /// Reproduces the exact library directory structure under DestinationFolder (default true).
    /// Guarantees zero broken references without modifying the .nki.
    /// </summary>
    public bool PreserveDirectoryTree { get; set; } = true;

    /// <summary>
    /// Always copies all .nkr resource files found under the library root, preserving relative paths.
    /// </summary>
    public bool IncludeNkrFiles { get; set; } = true;

    /// <summary>
    /// Always copies all .nicnt files found under the library root, preserving relative paths.
    /// </summary>
    public bool IncludeNicntFiles { get; set; } = true;

    /// <summary>
    /// Packs extracted/resolved samples into a dedicated .nkx archive.
    /// WARNING: requires resaving the instrument in Kontakt after resolving dependencies on first load.
    /// </summary>
    public bool PackSamplesIntoDedicatedNkx { get; set; }

    public string DedicatedNkxFileName { get; set; } = "Samples.nkx";

    /// <summary>
    /// Compresses .wav samples to .ncw while keeping existing .ncw files untouched.
    /// WARNING: requires resaving the instrument in Kontakt after resolving dependencies on first load.
    /// </summary>
    public bool CompressWavToNcw { get; set; }

    public CollisionPolicy CollisionPolicy { get; set; } = CollisionPolicy.Overwrite;
}

public sealed class NkiExportResult
{
    public int InstrumentsCopied { get; set; }
    public int MonolithInstruments { get; set; }
    public int NkrFilesCopied { get; set; }
    public int NicntFilesCopied { get; set; }
    public int SamplesCopied { get; set; }
    public int SamplesSkippedDuplicate { get; set; }
    public int WavConvertedToNcw { get; set; }
    public int DedicatedNkxCreated { get; set; }
    public int RebuiltNkxCount { get; set; }
    public long TotalBytesWritten { get; set; }
    public TimeSpan Elapsed { get; set; }

    public List<string> MissingSamples { get; } = [];
    public List<string> Errors { get; } = [];
    public List<string> Warnings { get; } = [];

    public bool HasWarnings => Warnings.Count > 0 || MissingSamples.Count > 0;
    public bool IsSuccess => InstrumentsCopied > 0 && Errors.Count == 0;
}

/// <summary>
/// Exports one or more Kontakt .nki instruments (copied byte-for-byte without modification)
/// along with their resolved samples, .nkr resource files, and .nicnt library files.
/// Never modifies the source library directory.
/// </summary>
public sealed class NkiExtractorService
{
    private readonly AudioConverterService _audioConverter = new();

    public async Task<NkiExportResult> ExportAsync(
        IReadOnlyList<string> nkiPaths,
        NkiExportOptions options,
        IProgress<TaskProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var result = new NkiExportResult();

        if (nkiPaths == null || nkiPaths.Count == 0)
            throw new ArgumentException("No .nki files selected.", nameof(nkiPaths));

        if (string.IsNullOrWhiteSpace(options.DestinationFolder))
            throw new ArgumentException("Destination folder is required.", nameof(options));

        string targetRoot = Path.GetFullPath(options.DestinationFolder);
        ExtendedPath.CreateDirectory(targetRoot);

        if (options.PackSamplesIntoDedicatedNkx)
            result.Warnings.Add("Samples were packed into a dedicated .nkx archive: resave the instrument in Kontakt after resolving dependencies on first load.");

        if (options.CompressWavToNcw)
            result.Warnings.Add("WAV samples were compressed to NCW: resave the instrument in Kontakt after resolving dependencies on first load.");

        // Pass 1: Build global deduplicated worklists across all selected instruments
        var uniqueNkis = new List<(string NkiPath, string LibraryRoot, bool IsMonolith)>();
        var seenNkiPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var uniqueSamples = new List<ResolvedSample>();
        var seenSampleKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenSampleDestRel = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var uniqueNkr = new List<(string SourcePath, string LibraryRoot)>();
        var seenNkr = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var uniqueNicnt = new List<(string SourcePath, string LibraryRoot)>();
        var seenNicnt = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenMissing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Keep resolvers alive for archive-backed samples until Pass 2 finishes
        var activeResolvers = new List<NkiSampleResolver>();

        // Staging folders: one shared folder for PackSamplesIntoDedicatedNkx,
        // or one folder per original .nkx archive when PreserveDirectoryTree is enabled.
        string? stagingDir = null;
        string? perArchiveStagingRoot = null;
        var archiveStagingDirs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var sampleTargetsToPack = new List<string>();

        try
        {
            if (options.PackSamplesIntoDedicatedNkx)
            {
                stagingDir = Path.Combine(Path.GetTempPath(), "KuLT", "NkiExtractorStaging", Guid.NewGuid().ToString("N"));
                ExtendedPath.CreateDirectory(stagingDir);
            }
            else if (options.PreserveDirectoryTree)
            {
                perArchiveStagingRoot = Path.Combine(Path.GetTempPath(), "KuLT", "NkiExtractorStaging", Guid.NewGuid().ToString("N"));
                ExtendedPath.CreateDirectory(perArchiveStagingRoot);
            }

            // Instantiate key provider once (loads nklibs.db if available, otherwise empty)
            var keyProvider = NkiKeyProvider.CreateDefault(nkiPaths[0]);

            int totalNkis = nkiPaths.Count;
            for (int idx = 0; idx < totalNkis; idx++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string nkiPath = Path.GetFullPath(nkiPaths[idx]);

                if (!seenNkiPaths.Add(nkiPath))
                    continue;

                if (!File.Exists(nkiPath))
                {
                    result.Errors.Add($"Instrument not found: {nkiPath}");
                    continue;
                }

                string nkiName = Path.GetFileName(nkiPath);
                progress?.Report(new TaskProgress
                {
                    CurrentItemName = nkiName,
                    ItemsProcessed = idx,
                    TotalItems = totalNkis,
                    Message = $"Scanning dependencies for {nkiName} ({idx + 1}/{totalNkis})..."
                });

                try
                {
                    var opened = NksContainerReader.OpenFile(nkiPath, keyProvider);
                    var preset = NkiZoneExtractor.Extract(opened, nkiPath);

                    var resolver = new NkiSampleResolver(nkiPath, opened.MonolithTable, keyProvider);
                    activeResolvers.Add(resolver);
                    string libraryRoot = resolver.LibraryRoot;

                    if (PathSafety.IsWithin(libraryRoot, targetRoot) || PathSafety.IsWithin(targetRoot, libraryRoot))
                    {
                        string overlapMsg = $"Destination overlaps library root '{libraryRoot}'. Choose a separate folder to keep the source library untouched.";
                        if (!result.Warnings.Contains(overlapMsg))
                            result.Warnings.Add(overlapMsg);
                    }

                    bool isMonolith = opened.MonolithTable != null;
                    uniqueNkis.Add((nkiPath, libraryRoot, isMonolith));

                    if (options.IncludeNkrFiles)
                        CollectCompanionFiles(libraryRoot, "*.nkr", seenNkr, uniqueNkr);

                    if (options.IncludeNicntFiles)
                        CollectCompanionFiles(libraryRoot, "*.nicnt", seenNicnt, uniqueNicnt);

                    if (isMonolith)
                        continue;

                    foreach (var sampleRef in preset.SampleFilenames.Concat(preset.SpecialFilenames))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (string.IsNullOrWhiteSpace(sampleRef))
                            continue;

                        var resolved = resolver.Resolve(sampleRef);
                        if (resolved == null)
                        {
                            if (seenMissing.Add(sampleRef))
                                result.MissingSamples.Add(sampleRef);
                            continue;
                        }

                        string destRelPath = BuildSampleRelativePath(resolved, options.PreserveDirectoryTree);
                        if (!seenSampleKeys.Add(resolved.SourceDescription) || !seenSampleDestRel.Add(destRelPath))
                        {
                            result.SamplesSkippedDuplicate++;
                            continue;
                        }

                        uniqueSamples.Add(resolved);
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    result.Errors.Add($"{nkiName}: {ex.Message}");
                }
            }

            // Pass 2: Execute export from the global deduplicated lists
            if (options.CreateLibrarySubfolder && uniqueNkis.Count > 0)
            {
                string libRoot = uniqueNkis[0].LibraryRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string libFolder = Path.GetFileName(libRoot);
                string dstFolder = Path.GetFileName(targetRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (!string.IsNullOrWhiteSpace(libFolder) && !string.Equals(libFolder, dstFolder, StringComparison.OrdinalIgnoreCase))
                {
                    targetRoot = Path.Combine(targetRoot, libFolder);
                    ExtendedPath.CreateDirectory(targetRoot);
                }
            }

            int totalWorkItems = uniqueNkis.Count + uniqueNkr.Count + uniqueNicnt.Count + uniqueSamples.Count;
            int processedWorkItems = 0;

            // 2a. Copy original .nki instruments byte-for-byte
            foreach (var (nkiPath, libraryRoot, isMonolith) in uniqueNkis)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string nkiName = Path.GetFileName(nkiPath);
                string nkiRel = options.PreserveDirectoryTree
                    ? Path.GetRelativePath(libraryRoot, nkiPath)
                    : nkiName;
                string nkiDest = ResolveDestinationPath(targetRoot, nkiRel, options.CollisionPolicy);
                if (!string.IsNullOrEmpty(nkiDest))
                {
                    long written = CopyFileReadOnly(nkiPath, nkiDest);
                    result.InstrumentsCopied++;
                    result.TotalBytesWritten += written;
                    if (isMonolith)
                        result.MonolithInstruments++;
                }

                processedWorkItems++;
                progress?.Report(new TaskProgress
                {
                    CurrentItemName = nkiName,
                    ItemsProcessed = processedWorkItems,
                    TotalItems = totalWorkItems,
                    Message = $"Copied instrument {nkiName} ({processedWorkItems}/{totalWorkItems})..."
                });
            }

            // 2b. Copy deduplicated .nkr and .nicnt companion files
            CopyCollectedCompanions(uniqueNkr, targetRoot, options, result, isNkr: true, ref processedWorkItems, totalWorkItems, progress, cancellationToken);
            CopyCollectedCompanions(uniqueNicnt, targetRoot, options, result, isNkr: false, ref processedWorkItems, totalWorkItems, progress, cancellationToken);

            // 2c. Copy/extract deduplicated samples
            for (int si = 0; si < uniqueSamples.Count; si++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var resolved = uniqueSamples[si];

                bool isFromNkx = resolved.SourceKind == ResolvedSampleSourceKind.Archive &&
                                 !string.IsNullOrWhiteSpace(resolved.ArchiveRelativePath) &&
                                 resolved.ArchiveRelativePath.EndsWith(".nkx", StringComparison.OrdinalIgnoreCase);

                bool isFromNkr = resolved.SourceKind == ResolvedSampleSourceKind.Archive &&
                                 !string.IsNullOrWhiteSpace(resolved.ArchiveRelativePath) &&
                                 resolved.ArchiveRelativePath.EndsWith(".nkr", StringComparison.OrdinalIgnoreCase);

                // When .nkr files are already copied as companions and we preserve the tree, skip extracting loose copies.
                if (isFromNkr && options.PreserveDirectoryTree && options.IncludeNkrFiles && !options.PackSamplesIntoDedicatedNkx)
                {
                    processedWorkItems++;
                    continue;
                }

                string sampleBaseRoot;
                string destRelPath;
                if (stagingDir != null)
                {
                    sampleBaseRoot = stagingDir;
                    destRelPath = BuildSampleRelativePath(resolved, options.PreserveDirectoryTree);
                }
                else if (isFromNkx && options.PreserveDirectoryTree && perArchiveStagingRoot != null)
                {
                    string archRel = resolved.ArchiveRelativePath!;
                    if (!archiveStagingDirs.TryGetValue(archRel, out var archStage))
                    {
                        archStage = Path.Combine(perArchiveStagingRoot, $"arch_{archiveStagingDirs.Count:D4}");
                        ExtendedPath.CreateDirectory(archStage);
                        archiveStagingDirs[archRel] = archStage;
                    }
                    sampleBaseRoot = archStage;
                    destRelPath = resolved.RelativePath.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
                }
                else
                {
                    sampleBaseRoot = targetRoot;
                    destRelPath = BuildSampleRelativePath(resolved, options.PreserveDirectoryTree);
                }

                string sampleDest = ResolveDestinationPath(sampleBaseRoot, destRelPath, options.CollisionPolicy);

                if (!string.IsNullOrEmpty(sampleDest))
                {
                    string? sampleDestDir = Path.GetDirectoryName(sampleDest);
                    if (!string.IsNullOrEmpty(sampleDestDir))
                        ExtendedPath.CreateDirectory(sampleDestDir);

                    bool isWav = resolved.Extension.Equals(".wav", StringComparison.OrdinalIgnoreCase);

                    if (options.CompressWavToNcw && isWav)
                    {
                        string ncwDest = Path.ChangeExtension(sampleDest, ".ncw");
                        ncwDest = ResolveDestinationPath(sampleBaseRoot, Path.GetRelativePath(sampleBaseRoot, ncwDest), options.CollisionPolicy);
                        if (!string.IsNullOrEmpty(ncwDest))
                        {
                            ConvertSampleWavToNcw(resolved, ncwDest);
                            result.WavConvertedToNcw++;
                            result.SamplesCopied++;
                            result.TotalBytesWritten += SafeFileLength(ncwDest);
                            if (stagingDir != null)
                                sampleTargetsToPack.Add(ncwDest);
                        }
                    }
                    else if (resolved.SourceKind == ResolvedSampleSourceKind.Disk && File.Exists(resolved.SourceFilePath))
                    {
                        long written = CopyFileReadOnly(resolved.SourceFilePath, sampleDest);
                        result.SamplesCopied++;
                        result.TotalBytesWritten += written;
                        if (stagingDir != null)
                            sampleTargetsToPack.Add(sampleDest);
                    }
                    else
                    {
                        byte[] data = resolved.ReadBytes();
                        await File.WriteAllBytesAsync(sampleDest, data, cancellationToken);
                        result.SamplesCopied++;
                        result.TotalBytesWritten += data.LongLength;
                        if (stagingDir != null)
                            sampleTargetsToPack.Add(sampleDest);
                    }
                }

                processedWorkItems++;
                if (si % 20 == 0 || si == uniqueSamples.Count - 1)
                {
                    progress?.Report(new TaskProgress
                    {
                        CurrentItemName = Path.GetFileName(destRelPath),
                        ItemsProcessed = processedWorkItems,
                        TotalItems = totalWorkItems,
                        Message = $"Exporting sample {si + 1}/{uniqueSamples.Count}..."
                    });
                }
            }

            // 2d. Rebuild original .nkx archives at their exact relative path (when PreserveDirectoryTree = true and not packing a dedicated .nkx)
            if (!options.PackSamplesIntoDedicatedNkx && archiveStagingDirs.Count > 0)
            {
                foreach (var (archRel, archStage) in archiveStagingDirs)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string outputNkxPath = ResolveDestinationPath(targetRoot, archRel, options.CollisionPolicy);
                    if (string.IsNullOrEmpty(outputNkxPath))
                        continue;

                    string? nkxParent = Path.GetDirectoryName(outputNkxPath);
                    if (!string.IsNullOrEmpty(nkxParent))
                        ExtendedPath.CreateDirectory(nkxParent);

                    string nkxName = Path.GetFileName(outputNkxPath);
                    progress?.Report(new TaskProgress
                    {
                        CurrentItemName = nkxName,
                        ItemsProcessed = processedWorkItems,
                        TotalItems = totalWorkItems,
                        Message = $"Rebuilding archive {archRel}..."
                    });

                    var packResult = await NkxArchiveWriter.PackAsync(new NkxArchiveWriter.PackOptions
                    {
                        OutputFilePath = outputNkxPath,
                        SourcePathOrFileList = archStage,
                        SourceBaseDirectory = archStage,
                        RootDirectoryName = string.Empty
                    }, cancellationToken: cancellationToken);

                    if (packResult.IsSuccess)
                    {
                        result.RebuiltNkxCount += packResult.VolumeFilePaths.Count;
                    }
                    else
                    {
                        foreach (var err in packResult.FailedFiles)
                            result.Errors.Add($"NKX rebuild failed ({archRel}): {err}");
                    }
                }
            }

            // 2e. Optional: pack staged samples into a dedicated .nkx archive
            if (options.PackSamplesIntoDedicatedNkx && stagingDir != null && sampleTargetsToPack.Count > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string nkxName = string.IsNullOrWhiteSpace(options.DedicatedNkxFileName)
                    ? "Samples.nkx"
                    : options.DedicatedNkxFileName.Trim();
                if (!nkxName.EndsWith(".nkx", StringComparison.OrdinalIgnoreCase))
                    nkxName += ".nkx";

                string nkxDir = options.PreserveDirectoryTree
                    ? Path.Combine(targetRoot, "Samples")
                    : targetRoot;
                ExtendedPath.CreateDirectory(nkxDir);
                string outputNkxPath = Path.Combine(nkxDir, nkxName);

                progress?.Report(new TaskProgress
                {
                    CurrentItemName = nkxName,
                    ItemsProcessed = processedWorkItems,
                    TotalItems = totalWorkItems,
                    Message = $"Packing {sampleTargetsToPack.Count} sample(s) into {nkxName}..."
                });

                var packResult = await NkxArchiveWriter.PackAsync(new NkxArchiveWriter.PackOptions
                {
                    OutputFilePath = outputNkxPath,
                    SourcePathOrFileList = stagingDir,
                    SourceBaseDirectory = stagingDir,
                    RootDirectoryName = string.Empty
                }, cancellationToken: cancellationToken);

                if (packResult.IsSuccess)
                {
                    result.DedicatedNkxCreated = packResult.VolumeFilePaths.Count;
                    result.TotalBytesWritten += packResult.VolumeFilePaths.Sum(SafeFileLength);
                }
                else
                {
                    foreach (var err in packResult.FailedFiles)
                        result.Errors.Add($"NKX pack failed: {err}");
                }
            }
        }
        finally
        {
            foreach (var r in activeResolvers)
                r.Dispose();

            if (stagingDir != null)
            {
                try
                {
                    if (Directory.Exists(stagingDir))
                        Directory.Delete(stagingDir, recursive: true);
                }
                catch
                {
                    // Ignore cleanup failures in temp folder.
                }
            }

            if (perArchiveStagingRoot != null)
            {
                try
                {
                    if (Directory.Exists(perArchiveStagingRoot))
                        Directory.Delete(perArchiveStagingRoot, recursive: true);
                }
                catch
                {
                    // Ignore cleanup failures in temp folder.
                }
            }
        }

        sw.Stop();
        result.Elapsed = sw.Elapsed;

        progress?.Report(new TaskProgress
        {
            ItemsProcessed = nkiPaths.Count,
            TotalItems = nkiPaths.Count,
            Message = $"Done: {result.InstrumentsCopied} instrument(s), {result.SamplesCopied} sample(s), {result.NkrFilesCopied} .nkr, {result.NicntFilesCopied} .nicnt."
        });

        return result;
    }

    private void ConvertSampleWavToNcw(ResolvedSample resolved, string destNcwPath)
    {
        if (resolved.SourceKind == ResolvedSampleSourceKind.Disk && File.Exists(resolved.SourceFilePath))
        {
            _audioConverter.ConvertAudioFile(resolved.SourceFilePath, destNcwPath, AudioExportFormat.Ncw);
            return;
        }

        string tempWav = Path.Combine(Path.GetTempPath(), "KuLT", "NkiExtractorStaging", $"{Guid.NewGuid():N}.wav");
        try
        {
            string? tempDir = Path.GetDirectoryName(tempWav);
            if (!string.IsNullOrEmpty(tempDir))
                ExtendedPath.CreateDirectory(tempDir);

            File.WriteAllBytes(tempWav, resolved.ReadBytes());
            _audioConverter.ConvertAudioFile(tempWav, destNcwPath, AudioExportFormat.Ncw);
        }
        finally
        {
            try { if (File.Exists(tempWav)) File.Delete(tempWav); } catch { }
        }
    }

    private static string BuildSampleRelativePath(ResolvedSample resolved, bool preserveTree)
    {
        if (!preserveTree)
            return Path.GetFileName(resolved.RelativePath.Replace('/', Path.DirectorySeparatorChar));

        if (resolved.SourceKind == ResolvedSampleSourceKind.Disk)
            return resolved.RelativePath;

        if (resolved.SourceKind == ResolvedSampleSourceKind.Archive)
        {
            string archiveDir = !string.IsNullOrEmpty(resolved.ArchiveRelativePath)
                ? Path.GetDirectoryName(resolved.ArchiveRelativePath) ?? "Samples"
                : "Samples";
            string inner = resolved.RelativePath.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
            return Path.Combine(archiveDir, inner);
        }

        return Path.GetFileName(resolved.RelativePath);
    }

    private static void CollectCompanionFiles(
        string libraryRoot,
        string pattern,
        HashSet<string> seen,
        List<(string SourcePath, string LibraryRoot)> collected)
    {
        if (string.IsNullOrWhiteSpace(libraryRoot) || !Directory.Exists(libraryRoot))
            return;

        try
        {
            foreach (var file in Directory.EnumerateFiles(libraryRoot, pattern, SearchOption.AllDirectories))
            {
                if (seen.Add(Path.GetFullPath(file)))
                {
                    collected.Add((file, libraryRoot));
                }
            }
        }
        catch
        {
            // Ignore inaccessible folders.
        }
    }

    private static void CopyCollectedCompanions(
        List<(string SourcePath, string LibraryRoot)> files,
        string targetRoot,
        NkiExportOptions options,
        NkiExportResult result,
        bool isNkr,
        ref int processedWorkItems,
        int totalWorkItems,
        IProgress<TaskProgress>? progress,
        CancellationToken cancellationToken)
    {
        foreach (var (file, libraryRoot) in files)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string rel = options.PreserveDirectoryTree
                ? Path.GetRelativePath(libraryRoot, file)
                : Path.GetFileName(file);

            string dest = ResolveDestinationPath(targetRoot, rel, options.CollisionPolicy);
            if (!string.IsNullOrEmpty(dest))
            {
                try
                {
                    long written = CopyFileReadOnly(file, dest);
                    result.TotalBytesWritten += written;
                    if (isNkr) result.NkrFilesCopied++;
                    else result.NicntFilesCopied++;
                }
                catch (Exception ex)
                {
                    result.Warnings.Add($"Could not copy companion file '{Path.GetFileName(file)}': {ex.Message}");
                }
            }

            processedWorkItems++;
            progress?.Report(new TaskProgress
            {
                CurrentItemName = Path.GetFileName(file),
                ItemsProcessed = processedWorkItems,
                TotalItems = totalWorkItems,
                Message = $"Copied {Path.GetFileName(file)} ({processedWorkItems}/{totalWorkItems})..."
            });
        }
    }

    private static long CopyFileReadOnly(string sourcePath, string destPath)
    {
        string? dir = Path.GetDirectoryName(destPath);
        if (!string.IsNullOrEmpty(dir))
            ExtendedPath.CreateDirectory(dir);

        using var src = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var dst = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None);
        src.CopyTo(dst);
        return src.Length;
    }

    private static string ResolveDestinationPath(string baseDir, string relativePath, CollisionPolicy policy)
    {
        string sanitized = relativePath.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
        string candidate = Path.GetFullPath(Path.Combine(baseDir, sanitized));

        if (!PathSafety.IsWithin(baseDir, candidate) &&
            !string.Equals(Path.GetFullPath(baseDir), candidate, StringComparison.OrdinalIgnoreCase))
        {
            candidate = Path.Combine(baseDir, Path.GetFileName(sanitized));
        }

        if (!File.Exists(candidate))
            return candidate;

        return policy switch
        {
            CollisionPolicy.Skip => string.Empty,
            CollisionPolicy.Rename => GetUniquePath(candidate),
            _ => candidate
        };
    }

    private static string GetUniquePath(string path)
    {
        string dir = Path.GetDirectoryName(path) ?? string.Empty;
        string name = Path.GetFileNameWithoutExtension(path);
        string ext = Path.GetExtension(path);
        int i = 1;
        string next;
        do
        {
            next = Path.Combine(dir, $"{name}_{i++}{ext}");
        } while (File.Exists(next));
        return next;
    }

    private static long SafeFileLength(string path)
    {
        try { return new FileInfo(path).Length; } catch { return 0; }
    }
}
