namespace KLT.Application.Extraction;

using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using KLT.Application.Audio;
using KLT.Application.Common;
using KLT.Application.Tasks;
using NKXTool.Core;
using NKXTool.Core.Common;

public sealed class ExtractionService
{
    /// <summary>
    /// Largest entry kept in RAM for an audio conversion. Bigger entries are spooled to a temp
    /// file, so one large sample cannot allocate gigabytes while several entries run in parallel.
    /// </summary>
    private const long MaxBufferedEntryBytes = 32L * 1024 * 1024;

    /// <summary>Where entries too large to buffer are spooled during conversion. Purged by the app.</summary>
    public static string SpoolDirectory { get; } = Path.Combine(Path.GetTempPath(), "KuLT", "ExtractSpool");

    private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".nkx", ".nkr", ".nicnt", ".nks"
    };

    private readonly AudioConverterService _audioConverter = new();

    public static bool IsArchiveFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        string ext = Path.GetExtension(path);
        return SupportedExtensions.Contains(ext);
    }

    public List<string> DiscoverArchives(string sourcePath, bool includeSubfolders)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(sourcePath)) return result;

        if (ExtendedPath.Exists(sourcePath))
        {
            if (IsArchiveFile(sourcePath))
            {
                result.Add(Path.GetFullPath(sourcePath));
            }
            return result;
        }

        if (ExtendedPath.DirectoryExists(sourcePath))
        {
            var searchOption = includeSubfolders ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
            try
            {
                var dirInfo = new DirectoryInfo(sourcePath);
                foreach (var file in dirInfo.EnumerateFiles("*.*", searchOption))
                {
                    if (IsArchiveFile(file.FullName))
                    {
                        result.Add(file.FullName);
                    }
                }
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"[WARN] Could not enumerate archives in '{sourcePath}': {ex.Message}");
            }
        }

        return result.OrderBy(x => x).ToList();
    }

    /// <summary>
    /// Relative paths of the audio payloads stored in a Kontakt container, normalized with '/'.
    /// </summary>
    public List<string> GetAudioEntryPaths(string archivePath)
    {
        using var archive = NkxArchive.Open(archivePath);
        return archive.Entries
            .Where(e => !e.IsDirectory && AudioConverterService.IsAudioFile(e.RelativePath))
            .Select(e => e.RelativePath.Replace('\\', '/'))
            .ToList();
    }

    public async Task ExtractArchiveAsync(
        string archivePath,
        ArchiveExtractionOptions options,
        IProgress<TaskProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!ExtendedPath.Exists(archivePath))
            throw new FileNotFoundException("Archive file not found", archivePath);

        string targetDir = options.DestinationFolder;
        if (options.ExtractEachArchiveToOwnFolder)
        {
            string folderName = Path.GetFileNameWithoutExtension(archivePath);
            targetDir = Path.Combine(targetDir, folderName);
        }

        ExtendedPath.CreateDirectory(targetDir);

        using var archive = NkxArchive.Open(archivePath);
        var entriesToExtract = archive.Entries.Where(e => !e.IsDirectory).ToList();

        if (options.SelectedInternalEntries != null && options.SelectedInternalEntries.Count > 0)
        {
            entriesToExtract = entriesToExtract
                .Where(e => options.SelectedInternalEntries.Contains(e.RelativePath.Replace('\\', '/')))
                .ToList();
        }

        int total = entriesToExtract.Count;
        if (total == 0)
        {
            progress?.Report(new TaskProgress
            {
                ItemsProcessed = 0,
                TotalItems = 0,
                Message = "No matching entries found in archive."
            });
            return;
        }

        int processed = 0;
        int errorCount = 0;
        int replacedCount = 0;
        long totalBytes = entriesToExtract.Sum(e => e.Size);
        long processedBytes = 0;

        var createdDirs = new ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        createdDirs.TryAdd(targetDir, true);

        // Initial task log
        progress?.Report(new TaskProgress
        {
            ItemsProcessed = 0,
            TotalItems = total,
            BytesProcessed = 0,
            TotalBytes = totalBytes,
            Message = $"Extracting archive: {total} file(s)...",
            LogEntry = $"Starting extraction of '{Path.GetFileName(archivePath)}' ({total} file(s)) to '{targetDir}'."
        });

        int maxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount);
        var parallelOptions = new ParallelOptions
        {
            MaxDegreeOfParallelism = maxDegreeOfParallelism,
            CancellationToken = cancellationToken
        };

        // OpenEntryStream shares one file stream per reader, which is not thread-safe, and streaming
        // straight to disk must not serialize the whole extraction behind a global lock. One reader
        // per concurrent worker keeps reads parallel and every handle is released at the end.
        var readerPool = new ConcurrentBag<IArchiveReader>();
        using var readerSlots = new SemaphoreSlim(maxDegreeOfParallelism, maxDegreeOfParallelism);

        long lastReportTick = 0;
        void ReportProgress(int p, long b, string currentItem, string? logEntry = null, bool force = false)
        {
            if (progress == null) return;
            long now = Environment.TickCount64;
            if (force || p == 1 || p == total || (now - Volatile.Read(ref lastReportTick)) > 60 || !string.IsNullOrEmpty(logEntry))
            {
                Volatile.Write(ref lastReportTick, now);
                progress.Report(new TaskProgress
                {
                    ItemsProcessed = p,
                    TotalItems = total,
                    BytesProcessed = b,
                    TotalBytes = totalBytes,
                    CurrentItemName = currentItem,
                    Message = $"Extracting ({p}/{total} files)...",
                    LogEntry = logEntry
                });
            }
        }

        try
        {
            await Parallel.ForEachAsync(entriesToExtract, parallelOptions, async (entry, ct) =>
            {
                await readerSlots.WaitAsync(ct);

                IArchiveReader? reader = null;
                byte[]? bufferedBytes = null;
                string? spoolPath = null;
                string entryName = Path.GetFileName(entry.RelativePath);
                string destinationFilePath = string.Empty;

                try
                {
                    ct.ThrowIfCancellationRequested();

                    string relativePath = entry.RelativePath.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);

                    // A name holding a character Windows forbids cannot be written as it is: it is written
                    // encoded, and pack decodes it back to the name the instrument patches reference.
                    string diskRelativePath = ArchivePathCodec.Encode(relativePath);

                    destinationFilePath = Path.Combine(targetDir, diskRelativePath);

                    bool isAudioEntry = entryName.EndsWith(".ncw", StringComparison.OrdinalIgnoreCase) || entryName.EndsWith(".wav", StringComparison.OrdinalIgnoreCase);
                    if (options.AudioFormat != AudioExportFormat.Original && isAudioEntry)
                    {
                        string targetExt = AudioConverterService.GetTargetExtension(options.AudioFormat, Path.GetExtension(destinationFilePath));
                        destinationFilePath = Path.ChangeExtension(destinationFilePath, targetExt);
                    }

                    // An entry name is untrusted input and ".." survives ArchivePathCodec: without this
                    // guard a crafted archive would write anywhere on the disk.
                    if (!PathSafety.IsWithin(targetDir, destinationFilePath))
                    {
                        Interlocked.Increment(ref errorCount);
                        int unsafeP = Interlocked.Increment(ref processed);
                        long unsafeB = Interlocked.Add(ref processedBytes, entry.Size);
                        ReportProgress(unsafeP, unsafeB, entryName,
                            logEntry: $"[ERROR] Unsafe entry skipped: '{entry.RelativePath}'", force: unsafeP == total);
                        return;
                    }

                    // Handle collision
                    if (ExtendedPath.Exists(destinationFilePath))
                    {
                        switch (options.CollisionPolicy)
                        {
                            case CollisionPolicy.Skip:
                                int curP = Interlocked.Increment(ref processed);
                                long curB = Interlocked.Add(ref processedBytes, entry.Size);
                                ReportProgress(curP, curB, entryName);
                                return;

                            case CollisionPolicy.Rename:
                                destinationFilePath = GetUniqueFilePath(destinationFilePath);
                                break;

                            case CollisionPolicy.Overwrite:
                            default:
                                Interlocked.Increment(ref replacedCount);
                                break;
                        }
                    }

                    string? parentDir = Path.GetDirectoryName(destinationFilePath);
                    if (!string.IsNullOrEmpty(parentDir) && createdDirs.TryAdd(parentDir, true))
                    {
                        ExtendedPath.CreateDirectory(parentDir);
                    }

                    if (!readerPool.TryTake(out reader))
                    {
                        reader = NkxArchive.Open(archivePath);
                    }

                    if (options.AudioFormat == AudioExportFormat.Original || !isAudioEntry)
                    {
                        // Streamed copy: no full-size buffer in RAM, whatever the entry size.
                        using var entryStream = reader.OpenEntryStream(entry);
                        using var outStream = ExtendedPath.OpenWrite(destinationFilePath, 65536, asynchronous: true);
                        await entryStream.CopyToAsync(outStream, 65536, ct);
                    }
                    else if (entry.Size <= MaxBufferedEntryBytes && entry.Size <= int.MaxValue)
                    {
                        bufferedBytes = new byte[entry.Size];
                        if (entry.Size > 0)
                        {
                            using var entryStream = reader.OpenEntryStream(entry);
                            entryStream.ReadExactly(bufferedBytes);
                        }

                        _audioConverter.ConvertAudioBytes(bufferedBytes, entry.RelativePath, destinationFilePath, options.AudioFormat, options.DitherProfile);
                    }
                    else
                    {
                        // Conversion needs the payload decoded in memory; above the budget it is spooled
                        // to a temp file and converted from its path instead.
                        spoolPath = Path.Combine(SpoolDirectory, $"{Guid.NewGuid():N}{Path.GetExtension(entry.RelativePath)}");
                        ExtendedPath.CreateDirectory(SpoolDirectory);

                        using (var entryStream = reader.OpenEntryStream(entry))
                        using (var outStream = ExtendedPath.OpenWrite(spoolPath, 65536, asynchronous: true))
                        {
                            await entryStream.CopyToAsync(outStream, 65536, ct);
                        }

                        _audioConverter.ConvertAudioFile(spoolPath, destinationFilePath, options.AudioFormat, options.DitherProfile);
                    }

                    int doneP = Interlocked.Increment(ref processed);
                    long doneB = Interlocked.Add(ref processedBytes, entry.Size);

                    // Periodic milestone log entry (every 500 files or 25%) instead of flooding with each single file
                    string? milestoneLog = (total >= 100 && (doneP % 500 == 0 || doneP == total / 2))
                        ? $"Progress: {doneP}/{total} files processed ({doneP * 100 / total}%)..."
                        : null;

                    ReportProgress(doneP, doneB, entryName, milestoneLog, force: (doneP == total));
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    Interlocked.Increment(ref errorCount);

                    // Fallback: write raw uncompressed/unconverted bytes if audio conversion failed
                    try
                    {
                        if (bufferedBytes is { Length: > 0 } && !ExtendedPath.Exists(destinationFilePath))
                        {
                            ExtendedPath.WriteAllBytes(destinationFilePath, bufferedBytes);
                        }
                    }
                    catch { }

                    int curP = Interlocked.Increment(ref processed);
                    long curB = Interlocked.Add(ref processedBytes, entry.Size);
                    ReportProgress(curP, curB, entryName, logEntry: $"[ERROR] Failed to extract '{entry.RelativePath}': {ex.Message}", force: (curP == total));
                }
                finally
                {
                    if (spoolPath != null)
                    {
                        try { if (File.Exists(spoolPath)) File.Delete(spoolPath); } catch { }
                    }

                    if (reader != null)
                    {
                        readerPool.Add(reader);
                    }

                    readerSlots.Release();
                }
            });
        }
        finally
        {
            while (readerPool.TryTake(out var pooledReader))
            {
                pooledReader.Dispose();
            }
        }

        // Final completion log
        string finalSummary = $"Completed extraction of '{Path.GetFileName(archivePath)}': {processed}/{total} file(s) extracted ({errorCount} error(s)).";
        if (replacedCount > 0)
        {
            finalSummary = $"Completed extraction of '{Path.GetFileName(archivePath)}': {processed}/{total} file(s) extracted ({errorCount} error(s), {replacedCount} file(s) replaced).";
        }

        progress?.Report(new TaskProgress
        {
            ItemsProcessed = processed,
            TotalItems = total,
            BytesProcessed = processedBytes,
            TotalBytes = totalBytes,
            Percentage = 100,
            Message = finalSummary,
            LogEntry = finalSummary
        });
    }

    private static readonly object _renameLock = new();

    private static string GetUniqueFilePath(string filePath)
    {
        lock (_renameLock)
        {
            string dir = Path.GetDirectoryName(filePath) ?? "";
            string nameWithoutExt = Path.GetFileNameWithoutExtension(filePath);
            string ext = Path.GetExtension(filePath);

            int counter = 1;
            string uniquePath = filePath;
            while (ExtendedPath.Exists(uniquePath))
            {
                uniquePath = Path.Combine(dir, $"{nameWithoutExt}_{counter}{ext}");
                counter++;
            }
            return uniquePath;
        }
    }
}
