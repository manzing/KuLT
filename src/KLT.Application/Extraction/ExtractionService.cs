namespace KLT.Application.Extraction;

using System.IO;
using KLT.Application.Audio;
using KLT.Application.Tasks;
using NKXTool.Core;
using NKXTool.Core.Common;

public sealed class ExtractionService
{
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
            catch { }
        }

        return result.OrderBy(x => x).ToList();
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
        long totalBytes = entriesToExtract.Sum(e => e.Size);
        long processedBytes = 0;

        object archiveLock = new();
        var createdDirs = new System.Collections.Concurrent.ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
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

        await Parallel.ForEachAsync(entriesToExtract, parallelOptions, async (entry, ct) =>
        {
            ct.ThrowIfCancellationRequested();

            string entryName = Path.GetFileName(entry.RelativePath);
            string relativePath = entry.RelativePath.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);

            // A name holding a character Windows forbids cannot be written as it is: it is written
            // encoded, and pack decodes it back to the name the instrument patches reference.
            string diskRelativePath = ArchivePathCodec.Encode(relativePath);

            string destinationFilePath = Path.Combine(targetDir, diskRelativePath);

            bool isAudioEntry = entryName.EndsWith(".ncw", StringComparison.OrdinalIgnoreCase) || entryName.EndsWith(".wav", StringComparison.OrdinalIgnoreCase);
            if (options.AudioFormat != AudioExportFormat.Original && isAudioEntry)
            {
                string targetExt = AudioConverterService.GetTargetExtension(options.AudioFormat, Path.GetExtension(destinationFilePath));
                destinationFilePath = Path.ChangeExtension(destinationFilePath, targetExt);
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
                        break;
                }
            }

            string? parentDir = Path.GetDirectoryName(destinationFilePath);
            if (!string.IsNullOrEmpty(parentDir) && createdDirs.TryAdd(parentDir, true))
            {
                ExtendedPath.CreateDirectory(parentDir);
            }

            byte[] entryBytes;
            lock (archiveLock)
            {
                using var entryStream = archive.OpenEntryStream(entry);
                entryBytes = new byte[entry.Size];
                if (entry.Size > 0)
                {
                    entryStream.ReadExactly(entryBytes);
                }
            }

            try
            {
                if (options.AudioFormat != AudioExportFormat.Original && isAudioEntry)
                {
                    _audioConverter.ConvertAudioBytes(entryBytes, entry.RelativePath, destinationFilePath, options.AudioFormat, options.DitherProfile);
                }
                else
                {
                    await ExtendedPath.WriteAllBytesAsync(destinationFilePath, entryBytes, ct);
                }

                int curP = Interlocked.Increment(ref processed);
                long curB = Interlocked.Add(ref processedBytes, entry.Size);

                // Periodic milestone log entry (every 500 files or 25%) instead of flooding with each single file
                string? milestoneLog = (total >= 100 && (curP % 500 == 0 || curP == total / 2))
                    ? $"Progress: {curP}/{total} files processed ({curP * 100 / total}%)..."
                    : null;

                ReportProgress(curP, curB, entryName, milestoneLog, force: (curP == total));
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
                    if (entryBytes.Length > 0 && !ExtendedPath.Exists(destinationFilePath))
                    {
                        ExtendedPath.WriteAllBytes(destinationFilePath, entryBytes);
                    }
                }
                catch { }

                int curP = Interlocked.Increment(ref processed);
                long curB = Interlocked.Add(ref processedBytes, entry.Size);
                ReportProgress(curP, curB, entryName, logEntry: $"[ERROR] Failed to extract '{entry.RelativePath}': {ex.Message}", force: (curP == total));
            }
        });

        // Final completion log
        string finalSummary = $"Completed extraction of '{Path.GetFileName(archivePath)}': {processed}/{total} file(s) extracted ({errorCount} error(s)).";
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
