namespace KLT.Application.Conversion;

using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using ConNCW.Core.Models;
using ConNCW.Core.Ncw;
using ConNCW.Core.Resampler;
using ConNCW.Core.Signatures;
using ConNCW.Core.Wav;
using KLT.Application.Common;
using KLT.Application.Tasks;
using NKXTool.Core;
using NKXTool.Core.Common;
using NKXTool.Core.Containers.Nkx;

/// <summary>
/// High-performance Kontakt Library Conversion Engine.
/// Provides full functional parity with LiTE Converter v4:
/// - Mode 1: Simple 1:1 structural copy (24-bit -> 16-bit dithered)
/// - Mode 2: Advanced mode (Interactive pause, dummy fill, optional monolith merging)
/// - Mode 3: Sequential multi-library queue processing
/// - Mode 4: Strip material & insert silent NCW dummies (native bit depth kept)
/// </summary>
public sealed class LibraryConversionService
{
    private static readonly Lazy<SignatureStore> _signatures = new(() =>
    {
        string baseDir = AppContext.BaseDirectory;
        string[] probes =
        [
            Path.Combine(baseDir, "Signatures", "signatures.json"),
            Path.Combine(baseDir, "signatures.json"),
            @"D:\Docs\GitHub\conNCW-NG\src\ConNCW.Core\Signatures\signatures.json"
        ];
        foreach (var p in probes)
        {
            if (ExtendedPath.Exists(p)) return new SignatureStore(p);
        }
        return new SignatureStore([]);
    });

    private static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".ncw", ".wav"
    };

    /// <summary>
    /// Largest payload kept in RAM for a conversion. Bigger audio entries are spooled to a temp
    /// file and streamed through the converter, so a single large sample cannot exhaust memory.
    /// </summary>
    private const long MaxBufferedEntryBytes = 32L * 1024 * 1024;

    private static readonly string SpoolDirectory = Path.Combine(Path.GetTempPath(), "KuLT", "ConversionSpool");

    public async Task<LibraryConversionResult> ConvertLibraryAsync(
        LibraryConversionOptions options,
        IProgress<TaskProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var result = new LibraryConversionResult();

        string srcDir = Path.GetFullPath(options.SourceDirectory);
        string dstDir = Path.GetFullPath(options.DestinationDirectory);

        if (options.CreateSubfolderInDestination)
        {
            string libFolder = Path.GetFileName(srcDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            string dstFolder = Path.GetFileName(dstDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (!string.IsNullOrEmpty(libFolder) && !string.Equals(libFolder, dstFolder, StringComparison.OrdinalIgnoreCase))
            {
                dstDir = Path.Combine(dstDir, libFolder);
            }
        }

        if (!ExtendedPath.DirectoryExists(srcDir))
            throw new DirectoryNotFoundException($"Source library directory not found: {srcDir}");

        if (string.Equals(srcDir, dstDir, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Source and Destination directories must be different to prevent corrupting the original library.");

        // A nested destination makes the scan read its own output and can overwrite the library
        // being converted, whichever side is inside the other.
        if (PathSafety.IsWithin(srcDir, dstDir) || PathSafety.IsWithin(dstDir, srcDir))
            throw new InvalidOperationException("Source and Destination directories must not be nested inside each other.");

        ExtendedPath.CreateDirectory(dstDir);

        progress?.Report(new TaskProgress
        {
            Message = $"Scanning library assets in '{Path.GetFileName(srcDir)}'..."
        });

        // 1. Scan directory assets
        var allSourceFiles = Directory.GetFiles(srcDir, "*.*", SearchOption.AllDirectories).ToList();
        var nkxFiles = allSourceFiles
            .Where(f => f.EndsWith(".nkx", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".nks", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f)
            .ToList();

        var looseAudioFiles = allSourceFiles
            .Where(f => AudioExtensions.Contains(Path.GetExtension(f)))
            .OrderBy(f => f)
            .ToList();

        var externalFiles = allSourceFiles
            .Where(f => !f.EndsWith(".nkx", StringComparison.OrdinalIgnoreCase) &&
                        !f.EndsWith(".nks", StringComparison.OrdinalIgnoreCase) &&
                        !AudioExtensions.Contains(Path.GetExtension(f)))
            .OrderBy(f => f)
            .ToList();

        result.SourceTotalBytes = allSourceFiles.Sum(f => new FileInfo(f).Length);

        // Path length check
        if (options.CheckPathLengths)
        {
            foreach (var f in allSourceFiles)
            {
                string rel = Path.GetRelativePath(srcDir, f);
                string prospectiveDst = Path.Combine(dstDir, rel);
                if (prospectiveDst.Length > 245)
                {
                    string warn = $"Path length warning ({prospectiveDst.Length} chars): {rel}";
                    result.Warnings.Enqueue(warn);
                }
            }
        }

        // 2. Monolith Archives Processing
        if (options.MergeAllMonoliths && (nkxFiles.Count > 0 || looseAudioFiles.Count > 0))
        {
            await ProcessMergeAllModeAsync(nkxFiles, looseAudioFiles, srcDir, dstDir, options, result, progress, cancellationToken);
        }
        else
        {
            // Strict 1:1 Monolith mode (Modes 1, 2 without merge, 3, 4)
            string? runningStripPatterns = options.StripPatterns;
            bool skipFuturePauses = !string.IsNullOrWhiteSpace(runningStripPatterns);

            for (int i = 0; i < nkxFiles.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var nkx = nkxFiles[i];
                string relNkx = Path.GetRelativePath(srcDir, nkx);
                string targetNkx = Path.Combine(dstDir, relNkx);

                progress?.Report(new TaskProgress
                {
                    ItemsProcessed = i + 1,
                    TotalItems = nkxFiles.Count,
                    CurrentItemName = Path.GetFileName(nkx),
                    Message = $"Processing monolith [{i + 1}/{nkxFiles.Count}]: {Path.GetFileName(nkx)}"
                });

                bool shouldPromptPause = options.PauseAfterNkx && options.PauseHandler != null && !skipFuturePauses;

                var (newPatterns, applyToAll) = await ProcessSingleMonolithAsync(
                    nkx,
                    targetNkx,
                    options,
                    runningStripPatterns,
                    shouldPromptPause,
                    result,
                    progress,
                    cancellationToken);

                if (!string.IsNullOrWhiteSpace(newPatterns))
                {
                    runningStripPatterns = newPatterns;
                }
                if (applyToAll)
                {
                    skipFuturePauses = true;
                }

                result.MonolithsProcessed++;
            }

            // Process loose audio files outside monoliths
            if (looseAudioFiles.Count > 0)
            {
                await ProcessLooseAudioAsync(looseAudioFiles, srcDir, dstDir, options, runningStripPatterns, result, progress, cancellationToken);
            }
        }

        // 3. Copy External Non-Audio Files (.nki, .nkr, .nicnt, wallpapers, documents)
        progress?.Report(new TaskProgress
        {
            Message = "Copying non-audio library assets (.nki, .nkr, .nicnt, wallpapers)..."
        });

        int nonAudioCopied = 0;
        foreach (var item in externalFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Skip obsolete .nkc cache files if monoliths were merged
            if (options.MergeAllMonoliths && item.EndsWith(".nkc", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string rel = Path.GetRelativePath(srcDir, item);
            string targetPath = Path.Combine(dstDir, rel);
            string? dir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(dir) && !ExtendedPath.DirectoryExists(dir))
            {
                ExtendedPath.CreateDirectory(dir);
            }

            File.Copy(item, targetPath, overwrite: true);
            nonAudioCopied++;
        }
        result.ExternalFilesCopied = nonAudioCopied;

        // 4. Calculate Final Destination Total Bytes and Savings
        if (ExtendedPath.DirectoryExists(dstDir))
        {
            var dstFiles = Directory.GetFiles(dstDir, "*.*", SearchOption.AllDirectories);
            result.DestinationTotalBytes = dstFiles.Sum(f => new FileInfo(f).Length);
        }

        sw.Stop();
        result.Elapsed = sw.Elapsed;
        result.IsSuccess = result.Errors.Count == 0;

        string summary = $"Library conversion completed in {result.Elapsed.TotalSeconds:F1}s: " +
                         $"{result.MonolithsProcessed} monolith(s), {result.AudioSamplesConverted} sample(s) converted, " +
                         $"{result.DummiesInserted} dummy placeholder(s) inserted. Space saved: {result.SizeSavingsPercent:F1}%.";

        progress?.Report(new TaskProgress
        {
            Percentage = 100,
            Message = summary
        });

        return result;
    }

    private async Task<(string? confirmedPatterns, bool applyToAll)> ProcessSingleMonolithAsync(
        string sourceNkxPath,
        string destinationNkxPath,
        LibraryConversionOptions options,
        string? activeStripPatterns,
        bool shouldPromptPause,
        LibraryConversionResult result,
        IProgress<TaskProgress>? progress,
        CancellationToken cancellationToken)
    {
        string? targetDir = Path.GetDirectoryName(destinationNkxPath);
        if (!string.IsNullOrEmpty(targetDir) && !ExtendedPath.DirectoryExists(targetDir))
        {
            ExtendedPath.CreateDirectory(targetDir);
        }

        // Create isolated staging directory for unpacking and repacking
        string stagingDir = Path.Combine(targetDir ?? Path.GetTempPath(), $"_klt_tmp_{Guid.NewGuid():N}");
        ExtendedPath.CreateDirectory(stagingDir);

        bool applyToAll = false;
        string? effectivePatterns = activeStripPatterns;

        try
        {
            using var archive = NkxArchive.Open(sourceNkxPath);
            var entries = archive.Entries.Where(e => !e.IsDirectory).ToList();
            var audioEntries = entries.Where(e => IsAudioEntry(e.RelativePath)).ToList();
            var nonAudioEntries = entries.Where(e => !IsAudioEntry(e.RelativePath)).ToList();

            // Store initial audio inventory (RelativePath -> ChannelCount) for dummy fill verification
            var initialInventory = new ConcurrentDictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            object archiveLock = new();
            int maxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount);
            var parallelOptions = new ParallelOptions
            {
                MaxDegreeOfParallelism = maxDegreeOfParallelism,
                CancellationToken = cancellationToken
            };

            // Interactive Pause (Mode 2 Advanced or Mode 4 Strip) BEFORE heavy audio conversion
            PauseContext? pauseCtx = null;
            if (shouldPromptPause && options.PauseHandler != null)
            {
                string containerName = Path.GetFileName(sourceNkxPath);
                var sampleCatalog = audioEntries
                    .Select(e => new PauseSampleEntry
                    {
                        RelativePath = e.RelativePath,
                        SizeBytes = e.Size,
                        SourceContainer = containerName
                    })
                    .ToList();
                pauseCtx = new PauseContext(
                    Path.GetFileNameWithoutExtension(sourceNkxPath),
                    sampleCatalog,
                    entries.Count,
                    stagingDir);

                progress?.Report(new TaskProgress
                {
                    Message = $"Interactive pause active for '{Path.GetFileName(sourceNkxPath)}'. {audioEntries.Count} audio sample(s) found. Waiting for user input..."
                });

                var pauseResult = await options.PauseHandler(pauseCtx);
                if (pauseResult.Action == PauseAction.Cancel)
                {
                    throw new OperationCanceledException("Conversion cancelled during interactive pause.");
                }

                if (!string.IsNullOrWhiteSpace(pauseResult.ConfirmedStripPatterns))
                {
                    effectivePatterns = pauseResult.ConfirmedStripPatterns;
                }

                applyToAll = pauseResult.ApplyToAllRemainingMonoliths;
            }

            // Partition audio entries: stripped entries vs kept entries
            var stripRegexes = !string.IsNullOrWhiteSpace(effectivePatterns)
                ? PauseContext.CompileRegexes(effectivePatterns.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                : new List<Regex>();

            var keptAudioEntries = new List<ArchiveEntry>();
            var strippedAudioEntries = new List<ArchiveEntry>();

            foreach (var entry in audioEntries)
            {
                string fileName = Path.GetFileName(entry.RelativePath);
                bool isExcluded = stripRegexes.Count > 0 &&
                                  stripRegexes.Any(r => r.IsMatch(fileName) || r.IsMatch(entry.RelativePath));

                // Also honor manual exclusion/deletion recorded in pauseCtx
                if (pauseCtx != null &&
                    (pauseCtx.DeletedOrStrippedEntries.Contains(entry.RelativePath) ||
                     pauseCtx.DeletedOrStrippedEntries.Contains(fileName)))
                {
                    isExcluded = true;
                }

                if (isExcluded)
                {
                    strippedAudioEntries.Add(entry);
                }
                else
                {
                    keptAudioEntries.Add(entry);
                }
            }

            // 1. Handle stripped audio entries: BYPASS ReSampler/dither completely!
            // If dummy fill is enabled, probe channels (24 bytes) and write silent dummy NCW directly.
            int localDummies = 0;
            if (options.EnableDummyFill)
            {
                foreach (var stripped in strippedAudioEntries)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    int channels = ProbeChannelsFromArchiveEntry(archive, stripped, archiveLock);
                    string normalizedRel = StagingRelativePath(stripped.RelativePath);
                    initialInventory[normalizedRel] = channels;

                    string destPath = Path.Combine(stagingDir, normalizedRel);
                    destPath = Path.ChangeExtension(destPath, ".ncw");
                    string? destSubDir = Path.GetDirectoryName(destPath);
                    if (!string.IsNullOrEmpty(destSubDir) && !ExtendedPath.DirectoryExists(destSubDir))
                    {
                        ExtendedPath.CreateDirectory(destSubDir);
                    }

                    DummyAssetProvider.WriteDummyNcw(destPath, channels);
                    localDummies++;
                }
            }

            result.DummiesInserted += localDummies;

            // 2. Extract and convert ONLY kept audio entries in RAM
            int processedAudio = 0;
            int localAudioConverted = 0;
            int localAudioPreserved = 0;

            await Parallel.ForEachAsync(keptAudioEntries, parallelOptions, async (entry, ct) =>
            {
                ct.ThrowIfCancellationRequested();

                // Channels come from the 24-byte header, so the payload never has to be buffered
                // just to know how many channels a dummy placeholder needs.
                int channels = ProbeChannelsFromArchiveEntry(archive, entry, archiveLock);
                string normalizedRel = StagingRelativePath(entry.RelativePath);
                initialInventory[normalizedRel] = channels;

                string destPath = Path.Combine(stagingDir, normalizedRel);
                string? destSubDir = Path.GetDirectoryName(destPath);
                if (!string.IsNullOrEmpty(destSubDir) && !ExtendedPath.DirectoryExists(destSubDir))
                {
                    ExtendedPath.CreateDirectory(destSubDir);
                }

                if (options.WorkflowMode == ConversionWorkflowMode.Strip)
                {
                    // Mode 4: Preserve native audio payload without dither
                    ExtractAudioEntryPayload(archive, entry, destPath, archiveLock, preserveBytesOnly: true, options.ReSamplerProfileId);
                    Interlocked.Increment(ref localAudioPreserved);
                }
                else
                {
                    // Mode 1, 2, 3: Convert 24-bit to 16-bit dithered NCW
                    try
                    {
                        ExtractAudioEntryPayload(archive, entry, destPath, archiveLock, preserveBytesOnly: false, options.ReSamplerProfileId);
                        Interlocked.Increment(ref localAudioConverted);
                    }
                    catch (Exception ex)
                    {
                        // In case of corrupt audio, insert dummy placeholder if dummy fill is enabled
                        if (options.EnableDummyFill)
                        {
                            DummyAssetProvider.WriteDummyNcw(destPath, channels);
                            Interlocked.Increment(ref localDummies);
                            result.Warnings.Enqueue($"Corrupt sample '{entry.RelativePath}' replaced with silent dummy NCW: {ex.Message}");
                        }
                        else
                        {
                            throw;
                        }
                    }
                }

                int currentCount = Interlocked.Increment(ref processedAudio);
                if (currentCount % 25 == 0 || currentCount == keptAudioEntries.Count)
                {
                    progress?.Report(new TaskProgress
                    {
                        ItemsProcessed = currentCount,
                        TotalItems = keptAudioEntries.Count,
                        CurrentItemName = Path.GetFileName(entry.RelativePath),
                        Message = $"Converted audio [{currentCount}/{keptAudioEntries.Count}] from {Path.GetFileName(sourceNkxPath)}"
                    });
                }
            });

            result.AudioSamplesConverted += localAudioConverted;
            result.AudioSamplesPreserved += localAudioPreserved;

            // 3. Extract non-audio entries directly to staging
            foreach (var nonAudio in nonAudioEntries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string normalizedRel = StagingRelativePath(nonAudio.RelativePath);
                string destPath = Path.Combine(stagingDir, normalizedRel);
                string? destSubDir = Path.GetDirectoryName(destPath);
                if (!string.IsNullOrEmpty(destSubDir) && !ExtendedPath.DirectoryExists(destSubDir))
                {
                    ExtendedPath.CreateDirectory(destSubDir);
                }

                using var stream = archive.OpenEntryStream(nonAudio);
                using var outFs = ExtendedPath.OpenWrite(destPath);
                await stream.CopyToAsync(outFs, cancellationToken);
            }

            // 4. Dummy Fill safety check: Replace any manually stripped or deleted samples with silent dummies
            if (options.EnableDummyFill)
            {
                int dummiesAdded = 0;
                foreach (var kvp in initialInventory)
                {
                    string expectedPath = Path.Combine(stagingDir, kvp.Key);
                    // Also check .ncw extension
                    string expectedNcw = Path.ChangeExtension(expectedPath, ".ncw");

                    if (!ExtendedPath.Exists(expectedPath) && !ExtendedPath.Exists(expectedNcw))
                    {
                        DummyAssetProvider.WriteDummyNcw(expectedNcw, kvp.Value);
                        dummiesAdded++;
                    }
                }

                if (dummiesAdded > 0)
                {
                    result.DummiesInserted += dummiesAdded;
                    progress?.Report(new TaskProgress
                    {
                        Message = $"Inserted {dummiesAdded} dummy placeholder(s) for missing samples."
                    });
                }
            }

            // 5. Repack monolith using NkxArchiveWriter
            progress?.Report(new TaskProgress
            {
                Message = $"Repacking monolith container '{Path.GetFileName(destinationNkxPath)}'..."
            });

            string? rootDirName = entries.FirstOrDefault()?.RelativePath?.Split(['\\', '/']).FirstOrDefault();

            var packOptions = new NkxArchiveWriter.PackOptions
            {
                SourcePathOrFileList = stagingDir,
                OutputFilePath = destinationNkxPath,
                RootDirectoryName = !string.IsNullOrWhiteSpace(rootDirName) ? rootDirName : "Samples",
                MaxVolumeSize = NkxArchiveWriter.DefaultMaxVolumeBytes
            };

            var packProgress = new Progress<ExtractionProgress>(ep =>
            {
                progress?.Report(new TaskProgress
                {
                    ItemsProcessed = ep.ProcessedFiles,
                    TotalItems = ep.TotalFiles,
                    Message = $"Packing '{Path.GetFileName(destinationNkxPath)}' ({ep.ProcessedFiles}/{ep.TotalFiles})..."
                });
            });

            var packResult = await NkxArchiveWriter.PackAsync(packOptions, packProgress, cancellationToken);
            if (!packResult.IsSuccess)
            {
                throw new InvalidOperationException($"Failed to repack archive '{destinationNkxPath}'. Failed files: {packResult.FailedFiles.Count}");
            }

            return (effectivePatterns, applyToAll);
        }
        finally
        {
            if (options.CleanWorkFiles && ExtendedPath.DirectoryExists(stagingDir))
            {
                try
                {
                    Directory.Delete(stagingDir, recursive: true);
                }
                catch { }
            }
        }
    }

    private async Task ProcessMergeAllModeAsync(
        List<string> nkxFiles,
        List<string> looseAudioFiles,
        string sourceDir,
        string destinationDir,
        LibraryConversionOptions options,
        LibraryConversionResult result,
        IProgress<TaskProgress>? progress,
        CancellationToken cancellationToken)
    {
        string stagingDir = Path.Combine(destinationDir, $"_klt_merge_staging_{Guid.NewGuid():N}");
        ExtendedPath.CreateDirectory(stagingDir);

        try
        {
            var initialInventory = new ConcurrentDictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            string? effectivePatterns = options.StripPatterns;

            // Interactive Pause (Mode 2 or Mode 4) BEFORE conversion if requested
            PauseContext? pauseCtx = null;
            if (options.PauseAfterNkx && options.PauseHandler != null)
            {
                var sampleCatalog = new List<PauseSampleEntry>();
                int totalFiles = 0;
                foreach (var nkx in nkxFiles)
                {
                    using var archive = NkxArchive.Open(nkx);
                    string containerName = Path.GetFileName(nkx);
                    var audioEntries = archive.Entries.Where(e => !e.IsDirectory && IsAudioEntry(e.RelativePath));
                    foreach (var entry in audioEntries)
                    {
                        sampleCatalog.Add(new PauseSampleEntry
                        {
                            RelativePath = entry.RelativePath,
                            SizeBytes = entry.Size,
                            SourceContainer = containerName
                        });
                    }
                    totalFiles += archive.Entries.Count(e => !e.IsDirectory);
                }
                foreach (var loose in looseAudioFiles)
                {
                    long len = 0;
                    try { len = new FileInfo(loose).Length; } catch { }
                    sampleCatalog.Add(new PauseSampleEntry
                    {
                        RelativePath = Path.GetRelativePath(sourceDir, loose),
                        SizeBytes = len,
                        SourceContainer = "Loose"
                    });
                }
                totalFiles += looseAudioFiles.Count;

                pauseCtx = new PauseContext(options.MergeBaseName, sampleCatalog, totalFiles, stagingDir);
                var pauseResult = await options.PauseHandler(pauseCtx);
                if (pauseResult.Action == PauseAction.Cancel)
                {
                    throw new OperationCanceledException("Conversion cancelled during interactive pause.");
                }

                if (!string.IsNullOrWhiteSpace(pauseResult.ConfirmedStripPatterns))
                {
                    effectivePatterns = pauseResult.ConfirmedStripPatterns;
                }
            }

            var stripRegexes = !string.IsNullOrWhiteSpace(effectivePatterns)
                ? PauseContext.CompileRegexes(effectivePatterns.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                : new List<Regex>();

            object archiveLock = new();

            // 1. Unpack all monoliths into central staging directory
            foreach (var nkx in nkxFiles)
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var archive = NkxArchive.Open(nkx);
                var entries = archive.Entries.Where(e => !e.IsDirectory).ToList();

                foreach (var entry in entries)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string normalizedRel = StagingRelativePath(entry.RelativePath);
                    string destPath = Path.Combine(stagingDir, normalizedRel);
                    string? dir = Path.GetDirectoryName(destPath);
                    if (!string.IsNullOrEmpty(dir) && !ExtendedPath.DirectoryExists(dir))
                    {
                        ExtendedPath.CreateDirectory(dir);
                    }

                    // Merging several monoliths into one: two archives can carry the same relative
                    // path. Keep the first one and report it instead of overwriting silently.
                    if (ExtendedPath.Exists(destPath))
                    {
                        result.Warnings.Enqueue($"Duplicate path '{normalizedRel}' while merging libraries: kept the first occurrence.");
                        continue;
                    }

                    if (IsAudioEntry(entry.RelativePath))
                    {
                        string fileName = Path.GetFileName(entry.RelativePath);
                        bool isExcluded = stripRegexes.Count > 0 &&
                                          stripRegexes.Any(r => r.IsMatch(fileName) || r.IsMatch(entry.RelativePath));

                        if (pauseCtx != null &&
                            (pauseCtx.DeletedOrStrippedEntries.Contains(entry.RelativePath) ||
                             pauseCtx.DeletedOrStrippedEntries.Contains(fileName)))
                        {
                            isExcluded = true;
                        }

                        if (isExcluded)
                        {
                            if (options.EnableDummyFill)
                            {
                                int channels = ProbeChannelsFromArchiveEntry(archive, entry, archiveLock);
                                initialInventory[normalizedRel] = channels;
                                string dummyDest = Path.ChangeExtension(destPath, ".ncw");
                                DummyAssetProvider.WriteDummyNcw(dummyDest, channels);
                                result.DummiesInserted++;
                            }
                            continue;
                        }

                        int ch = ProbeChannelsFromArchiveEntry(archive, entry, archiveLock);
                        initialInventory[normalizedRel] = ch;

                        if (options.WorkflowMode == ConversionWorkflowMode.Strip)
                        {
                            ExtractAudioEntryPayload(archive, entry, destPath, archiveLock, preserveBytesOnly: true, options.ReSamplerProfileId);
                            result.AudioSamplesPreserved++;
                        }
                        else
                        {
                            ExtractAudioEntryPayload(archive, entry, destPath, archiveLock, preserveBytesOnly: false, options.ReSamplerProfileId);
                            result.AudioSamplesConverted++;
                        }
                    }
                    else
                    {
                        using var stream = archive.OpenEntryStream(entry);
                        using var outFs = ExtendedPath.OpenWrite(destPath);
                        await stream.CopyToAsync(outFs, cancellationToken);
                    }
                }
                result.MonolithsProcessed++;
            }

            // 2. Add loose audio files
            foreach (var loose in looseAudioFiles)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string rel = Path.GetRelativePath(sourceDir, loose);
                string destPath = Path.Combine(stagingDir, rel);
                string? dir = Path.GetDirectoryName(destPath);
                if (!string.IsNullOrEmpty(dir) && !ExtendedPath.DirectoryExists(dir))
                {
                    ExtendedPath.CreateDirectory(dir);
                }

                string fileName = Path.GetFileName(loose);
                bool isExcluded = stripRegexes.Count > 0 &&
                                  stripRegexes.Any(r => r.IsMatch(fileName) || r.IsMatch(rel));

                if (pauseCtx != null &&
                    (pauseCtx.DeletedOrStrippedEntries.Contains(rel) ||
                     pauseCtx.DeletedOrStrippedEntries.Contains(fileName)))
                {
                    isExcluded = true;
                }

                if (isExcluded)
                {
                    if (options.EnableDummyFill)
                    {
                        byte[] head = new byte[Math.Min(24, (int)new FileInfo(loose).Length)];
                        using (var fs = File.OpenRead(loose))
                        {
                            fs.ReadExactly(head);
                        }
                        int ch = ProbeChannels(head, loose);
                        initialInventory[rel] = ch;
                        string dummyDest = Path.ChangeExtension(destPath, ".ncw");
                        DummyAssetProvider.WriteDummyNcw(dummyDest, ch);
                        result.DummiesInserted++;
                    }
                    continue;
                }

                int channels = ProbeChannelsFromFile(loose);
                initialInventory[rel] = channels;

                if (options.WorkflowMode == ConversionWorkflowMode.Strip)
                {
                    using var source = new FileStream(loose, FileMode.Open, FileAccess.Read, FileShare.Read);
                    using var dest = ExtendedPath.OpenWrite(destPath, 65536);
                    source.CopyTo(dest);
                    result.AudioSamplesPreserved++;
                }
                else
                {
                    using var input = new FileStream(loose, FileMode.Open, FileAccess.Read, FileShare.Read);
                    ConvertAudioStreamTo16BitNcw(input, loose, destPath, options.ReSamplerProfileId);
                    result.AudioSamplesConverted++;
                }
            }

            // 3. Dummy Fill safety check
            if (options.EnableDummyFill)
            {
                int dummiesAdded = 0;
                foreach (var kvp in initialInventory)
                {
                    string expectedPath = Path.Combine(stagingDir, kvp.Key);
                    string expectedNcw = Path.ChangeExtension(expectedPath, ".ncw");

                    if (!ExtendedPath.Exists(expectedPath) && !ExtendedPath.Exists(expectedNcw))
                    {
                        DummyAssetProvider.WriteDummyNcw(expectedNcw, kvp.Value);
                        dummiesAdded++;
                    }
                }
                result.DummiesInserted += dummiesAdded;
            }

            // 4. Repack central monolith
            string finalArchiveDest = Path.Combine(destinationDir, $"{options.MergeBaseName}.nkx");
            var packOptions = new NkxArchiveWriter.PackOptions
            {
                SourcePathOrFileList = stagingDir,
                OutputFilePath = finalArchiveDest,
                MaxVolumeSize = NkxArchiveWriter.DefaultMaxVolumeBytes
            };

            await NkxArchiveWriter.PackAsync(packOptions, null, cancellationToken);
        }
        finally
        {
            if (options.CleanWorkFiles && ExtendedPath.DirectoryExists(stagingDir))
            {
                try
                {
                    Directory.Delete(stagingDir, recursive: true);
                }
                catch { }
            }
        }
    }

    /// <summary>
    /// Relative path used inside the staging folder. A name holding a character Windows forbids - a
    /// "*" in a library built on macOS, for instance - cannot be written as it is, so it is written
    /// encoded; the repacked archive decodes it back to the name the patches reference.
    /// </summary>
    private static string StagingRelativePath(string archiveRelativePath) =>
        ArchivePathCodec.Encode(archiveRelativePath.Replace('/', Path.DirectorySeparatorChar));

    private async Task ProcessLooseAudioAsync(
        List<string> looseAudioFiles,
        string sourceDir,
        string destinationDir,
        LibraryConversionOptions options,
        string? activeStripPatterns,
        LibraryConversionResult result,
        IProgress<TaskProgress>? progress,
        CancellationToken cancellationToken)
    {
        int maxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount);
        var parallelOptions = new ParallelOptions
        {
            MaxDegreeOfParallelism = maxDegreeOfParallelism,
            CancellationToken = cancellationToken
        };

        var stripRegexes = !string.IsNullOrWhiteSpace(activeStripPatterns)
            ? PauseContext.CompileRegexes(activeStripPatterns.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            : new List<Regex>();

        int count = 0;
        int localLooseConverted = 0;
        int localLoosePreserved = 0;
        int localLooseDummies = 0;

        await Parallel.ForEachAsync(looseAudioFiles, parallelOptions, async (audioFile, ct) =>
        {
            ct.ThrowIfCancellationRequested();
            string rel = Path.GetRelativePath(sourceDir, audioFile);
            string targetPath = Path.Combine(destinationDir, rel);

            // In LiTE Converter, loose audio files are saved as .ncw
            targetPath = Path.ChangeExtension(targetPath, ".ncw");

            string? dir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(dir) && !ExtendedPath.DirectoryExists(dir))
            {
                ExtendedPath.CreateDirectory(dir);
            }

            string fileName = Path.GetFileName(audioFile);
            bool isExcluded = stripRegexes.Count > 0 &&
                              stripRegexes.Any(r => r.IsMatch(fileName) || r.IsMatch(rel));

            if (isExcluded)
            {
                if (options.EnableDummyFill)
                {
                    byte[] head = new byte[Math.Min(24, (int)new FileInfo(audioFile).Length)];
                    using (var fs = File.OpenRead(audioFile))
                    {
                        fs.ReadExactly(head);
                    }
                    int ch = ProbeChannels(head, audioFile);
                    DummyAssetProvider.WriteDummyNcw(targetPath, ch);
                    Interlocked.Increment(ref localLooseDummies);
                }
                return;
            }

            byte[] bytes = await File.ReadAllBytesAsync(audioFile, ct);
            int channels = ProbeChannels(bytes, audioFile);

            if (options.WorkflowMode == ConversionWorkflowMode.Strip)
            {
                await ExtendedPath.WriteAllBytesAsync(targetPath, bytes, ct);
                Interlocked.Increment(ref localLoosePreserved);
            }
            else
            {
                try
                {
                    ConvertAudioBytesTo16BitNcw(bytes, audioFile, targetPath, options.ReSamplerProfileId);
                    Interlocked.Increment(ref localLooseConverted);
                }
                catch (Exception ex)
                {
                    if (options.EnableDummyFill)
                    {
                        DummyAssetProvider.WriteDummyNcw(targetPath, channels);
                        Interlocked.Increment(ref localLooseDummies);
                        result.Warnings.Enqueue($"Corrupt loose sample '{rel}' replaced with silent dummy NCW: {ex.Message}");
                    }
                    else
                    {
                        throw;
                    }
                }
            }

            int cur = Interlocked.Increment(ref count);
            if (cur % 50 == 0 || cur == looseAudioFiles.Count)
            {
                progress?.Report(new TaskProgress
                {
                    ItemsProcessed = cur,
                    TotalItems = looseAudioFiles.Count,
                    CurrentItemName = Path.GetFileName(audioFile),
                    Message = $"Processed loose audio [{cur}/{looseAudioFiles.Count}]"
                });
            }
        });

        result.AudioSamplesConverted += localLooseConverted;
        result.AudioSamplesPreserved += localLoosePreserved;
        result.DummiesInserted += localLooseDummies;
    }

    /// <summary>
    /// Extracts one audio entry into the staging folder with bounded memory: small payloads keep
    /// the previous in-RAM path, larger ones are spooled to a temp file and streamed.
    /// </summary>
    private static void ExtractAudioEntryPayload(
        IArchiveReader archive,
        ArchiveEntry entry,
        string destPath,
        object archiveLock,
        bool preserveBytesOnly,
        int ditherProfile)
    {
        if (entry.Size <= MaxBufferedEntryBytes && entry.Size <= int.MaxValue)
        {
            byte[] bytes;
            lock (archiveLock)
            {
                using var stream = archive.OpenEntryStream(entry);
                bytes = new byte[entry.Size];
                int totalRead = 0;
                while (totalRead < entry.Size)
                {
                    int r = stream.Read(bytes, totalRead, (int)entry.Size - totalRead);
                    if (r <= 0) break;
                    totalRead += r;
                }
            }

            if (preserveBytesOnly)
            {
                ExtendedPath.WriteAllBytes(destPath, bytes);
            }
            else
            {
                ConvertAudioBytesTo16BitNcw(bytes, entry.RelativePath, destPath, ditherProfile);
            }

            return;
        }

        string spoolPath = Path.Combine(SpoolDirectory, $"{Guid.NewGuid():N}{Path.GetExtension(entry.RelativePath)}");
        try
        {
            ExtendedPath.CreateDirectory(SpoolDirectory);
            lock (archiveLock)
            {
                using var stream = archive.OpenEntryStream(entry);
                using var outFs = ExtendedPath.OpenWrite(spoolPath, 65536);
                stream.CopyTo(outFs);
            }

            if (preserveBytesOnly)
            {
                using var spooled = new FileStream(spoolPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                using var dest = ExtendedPath.OpenWrite(destPath, 65536);
                spooled.CopyTo(dest);
                return;
            }

            using var input = new FileStream(spoolPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            ConvertAudioStreamTo16BitNcw(input, entry.RelativePath, destPath, ditherProfile);
        }
        finally
        {
            try
            {
                if (File.Exists(spoolPath)) File.Delete(spoolPath);
            }
            catch { }
        }
    }

    /// <summary>
    /// Reads a loose audio file header to learn its channel count without loading the sample.
    /// </summary>
    private static int ProbeChannelsFromFile(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            byte[] header = new byte[24];
            if (fs.Read(header, 0, 24) >= 24)
            {
                return ProbeChannels(header, path);
            }
        }
        catch { }

        return 2;
    }

    /// <summary>
    /// Pure in-memory conversion of audio bytes (.ncw or .wav) to 16-bit dithered NCW.
    /// </summary>
    private static void ConvertAudioBytesTo16BitNcw(byte[] inputBytes, string fileName, string destinationNcwPath, int ditherProfile)
    {
        using var ms = new MemoryStream(inputBytes, writable: false);
        ConvertAudioStreamTo16BitNcw(ms, fileName, destinationNcwPath, ditherProfile);
    }

    /// <summary>
    /// Same conversion as <see cref="ConvertAudioBytesTo16BitNcw"/>, from a stream, so a payload
    /// above the RAM budget can be converted straight from its temp file.
    /// </summary>
    private static void ConvertAudioStreamTo16BitNcw(Stream input, string fileName, string destinationNcwPath, int ditherProfile)
    {
        string ext = Path.GetExtension(fileName).ToLowerInvariant();

        WavFile wav;
        if (ext == ".ncw")
        {
            var ncw = NcwFile.Open(input, _signatures.Value, bypassSignature: true);
            wav = WavFile.FromNcw(ncw);
        }
        else
        {
            wav = WavFile.Open(input);
        }

        // Resample/dither to 16-bit if source is 24-bit or float
        if (wav.Format.BitsPerSample > 16 || wav.Format.IsFloat)
        {
            var resampleOptions = new ResampleOptions
            {
                TargetBits = 16,
                DitherProfile = ditherProfile,
                DitherAmount = 1.0,
                DoublePrecision = true
            };
            byte[] inWavBytes = wav.ToBytes();
            byte[] outWavBytes = NativeReSampler.Resample(inWavBytes, resampleOptions, (int)wav.Format.SampleRate);
            wav = WavFile.FromBytes(outWavBytes);
        }

        var interleaved = wav.GetInterleavedSamples();
        var outNcw = NcwFile.FromPcm(wav.Format, interleaved, "01A89ED631010000");

        string? dir = Path.GetDirectoryName(destinationNcwPath);
        if (!string.IsNullOrEmpty(dir) && !ExtendedPath.DirectoryExists(dir))
        {
            ExtendedPath.CreateDirectory(dir);
        }

        outNcw.Save(destinationNcwPath);
    }

    internal static bool IsAudioEntry(string relativePath)
    {
        string ext = Path.GetExtension(relativePath);
        return AudioExtensions.Contains(ext);
    }

    private static int ProbeChannels(byte[] bytes, string fileName)
    {
        if (bytes.Length < 24) return 2;
        string ext = Path.GetExtension(fileName).ToLowerInvariant();

        try
        {
            if (ext == ".ncw")
            {
                // In NCW, channels is uint16 at offset 8
                ushort ch = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(8, 2));
                if (ch is >= 1 and <= 32) return ch;
            }
            else if (ext == ".wav")
            {
                // In standard WAV PCM, channels is uint16 at offset 22
                ushort ch = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(22, 2));
                if (ch is >= 1 and <= 32) return ch;
            }
        }
        catch { }

        return 2;
    }

    private static int ProbeChannelsFromArchiveEntry(IArchiveReader archive, ArchiveEntry entry, object archiveLock)
    {
        string ext = Path.GetExtension(entry.RelativePath).ToLowerInvariant();
        try
        {
            lock (archiveLock)
            {
                using var stream = archive.OpenEntryStream(entry);
                byte[] header = new byte[24];
                int read = stream.Read(header, 0, 24);
                if (read >= 24)
                {
                    if (ext == ".ncw")
                    {
                        ushort ch = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(8, 2));
                        if (ch is >= 1 and <= 32) return ch;
                    }
                    else if (ext == ".wav")
                    {
                        ushort ch = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(22, 2));
                        if (ch is >= 1 and <= 32) return ch;
                    }
                }
            }
        }
        catch { }

        return 2;
    }
}
