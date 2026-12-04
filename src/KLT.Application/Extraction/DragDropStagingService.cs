namespace KLT.Application.Extraction;

using System.Diagnostics;
using System.IO;
using KLT.Application.Common;
using NKXTool.Core;
using NKXTool.Core.Common;

public sealed class DragDropStagingService
{
    private static readonly string RootStagingFolder = Path.Combine(Path.GetTempPath(), "KuLT", "DragDrop");
    private static readonly string LegacyRootStagingFolder = Path.Combine(Path.GetTempPath(), "KLT", "DragDrop");

    public static void CleanStaging()
    {
        DeleteDirectorySafe(RootStagingFolder);
        DeleteDirectorySafe(LegacyRootStagingFolder);

        // Also clean root parent directories if empty
        TryDeleteEmptyDirectory(Path.Combine(Path.GetTempPath(), "KuLT"));
        TryDeleteEmptyDirectory(Path.Combine(Path.GetTempPath(), "KLT"));
    }

    public static void CleanStagingOnStartup() => CleanStaging();
    public static void CleanStagingOnExit() => CleanStaging();

    private static void DeleteDirectorySafe(string dir)
    {
        try
        {
            if (ExtendedPath.DirectoryExists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
        catch
        {
            try
            {
                if (ExtendedPath.DirectoryExists(dir))
                {
                    foreach (var file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                    {
                        try { File.Delete(file); } catch { }
                    }
                    foreach (var sub in Directory.GetDirectories(dir, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length))
                    {
                        try { Directory.Delete(sub, false); } catch { }
                    }
                    try { Directory.Delete(dir, false); } catch { }
                }
            }
            catch { }
        }
    }

    private static void TryDeleteEmptyDirectory(string dir)
    {
        try
        {
            if (ExtendedPath.DirectoryExists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
            {
                Directory.Delete(dir, false);
            }
        }
        catch { }
    }

    public static string CreateSessionFolder()
    {
        string sessionDir = Path.Combine(RootStagingFolder, Guid.NewGuid().ToString("N"));
        ExtendedPath.CreateDirectory(sessionDir);
        return sessionDir;
    }

    public static async Task<List<string>> StageInternalEntriesAsync(
        string archivePath,
        IReadOnlyList<string> selectedRelativePaths,
        string sessionDir,
        CancellationToken cancellationToken = default)
    {
        var resultTopLevelItems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (!ExtendedPath.Exists(archivePath)) return resultTopLevelItems.ToList();

        using var archive = NkxArchive.Open(archivePath);

        // Filter entries matching the selected paths (either exact file match or files inside selected folder)
        var pathsSet = new HashSet<string>(selectedRelativePaths.Select(NormalizePath), StringComparer.OrdinalIgnoreCase);

        var entriesToStage = archive.Entries
            .Where(e => !e.IsDirectory)
            .Where(e =>
            {
                string norm = NormalizePath(e.RelativePath);
                if (pathsSet.Contains(norm)) return true;

                // Check if inside any selected folder
                return pathsSet.Any(p => norm.StartsWith(p + "/", StringComparison.OrdinalIgnoreCase));
            })
            .ToList();

        byte[] buffer = new byte[1024 * 1024]; // 1MB buffer

        foreach (var entry in entriesToStage)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string norm = NormalizePath(entry.RelativePath);

            // Determine if the entry was directly selected or inside a selected directory
            string targetSubPath;

            // Find matching root prefix
            string? matchedPrefix = pathsSet.FirstOrDefault(p => norm.Equals(p, StringComparison.OrdinalIgnoreCase) || norm.StartsWith(p + "/", StringComparison.OrdinalIgnoreCase));
            if (matchedPrefix != null && matchedPrefix.Contains('/'))
            {
                // Preserve the name of the selected folder or file
                string parentPrefix = Path.GetDirectoryName(matchedPrefix.Replace('/', Path.DirectorySeparatorChar))?.Replace('\\', '/') ?? "";
                if (!string.IsNullOrEmpty(parentPrefix))
                {
                    targetSubPath = norm.Substring(parentPrefix.Length).TrimStart('/');
                }
                else
                {
                    targetSubPath = norm;
                }
            }
            else
            {
                targetSubPath = norm;
            }

            // A name holding a character Windows forbids cannot be staged as it is: it is encoded,
            // and pack decodes it back.
            string stagingSubPath = ArchivePathCodec.Encode(
                targetSubPath.Replace('/', Path.DirectorySeparatorChar));

            string outFilePath = Path.Combine(sessionDir, stagingSubPath);
            if (!PathSafety.IsWithin(sessionDir, outFilePath))
            {
                // An entry name must never escape the staging session folder: ".." is not a
                // forbidden Windows character, so ArchivePathCodec keeps it as it is.
                Trace.WriteLine($"[WARN] Skipped unsafe staging entry: '{entry.RelativePath}'");
                continue;
            }

            string? outDir = Path.GetDirectoryName(outFilePath);
            if (!string.IsNullOrEmpty(outDir))
            {
                ExtendedPath.CreateDirectory(outDir);
            }

            // Record top-level item to pass to Windows Shell DataObject
            string relativeTop = stagingSubPath.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries)[0];
            resultTopLevelItems.Add(Path.Combine(sessionDir, relativeTop));

            using var entryStream = archive.OpenEntryStream(entry);
            using var fileStream = ExtendedPath.OpenWrite(outFilePath, 65536, asynchronous: true);

            int bytesRead;
            while ((bytesRead = await entryStream.ReadAsync(buffer, 0, buffer.Length, cancellationToken)) > 0)
            {
                await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken);
            }
        }

        return resultTopLevelItems.ToList();
    }

    public static void SafeDeleteSessionFolder(string sessionDir)
    {
        try
        {
            if (ExtendedPath.DirectoryExists(sessionDir))
            {
                ExtendedPath.DeleteDirectory(sessionDir, recursive: true);
            }
        }
        catch { }
    }

    private static string NormalizePath(string path) => path.Replace('\\', '/').Trim('/');
}
