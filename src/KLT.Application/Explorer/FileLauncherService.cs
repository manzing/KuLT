namespace KLT.Application.Explorer;

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using KLT.Application.Common;

public sealed class FileLauncherService
{
    private static readonly string PreviewRoot = Path.Combine(Path.GetTempPath(), "KuLT", "ExternalPreview");
    private static readonly string LegacyPreviewRoot = Path.Combine(Path.GetTempPath(), "KLT", "ExternalPreview");

    public static void CleanExternalPreviewCache()
    {
        DeleteDirectorySafe(PreviewRoot);
        DeleteDirectorySafe(LegacyPreviewRoot);
    }

    private static void DeleteDirectorySafe(string dir)
    {
        try
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
        catch { }
    }

    public static async Task<string> EnsureLocalFileAsync(ExplorerItem item, ExplorerService explorerService, CancellationToken ct = default)
    {
        // 1. If item is an actual physical disk file or folder
        if (!item.IsVirtual && (File.Exists(item.FullPath) || Directory.Exists(item.FullPath)))
        {
            return item.FullPath;
        }

        // 2. If item is virtual inside an archive container
        if (item.IsVirtual && item.ArchiveEntry != null && !string.IsNullOrEmpty(item.ContainerPath))
        {
            string containerName = Path.GetFileName(item.ContainerPath);
            string subDir = Path.GetDirectoryName(item.VirtualPath.Replace('/', Path.DirectorySeparatorChar)) ?? "";
            string targetDir = Path.Combine(PreviewRoot, containerName, subDir);

            string targetFile = Path.Combine(targetDir, item.Name);
            if (!PathSafety.IsWithin(PreviewRoot, targetFile))
            {
                // An entry name must never write outside the preview cache.
                targetDir = Path.Combine(PreviewRoot, containerName);
                targetFile = Path.Combine(targetDir, Path.GetFileName(item.Name));
            }

            if (!Directory.Exists(targetDir))
            {
                Directory.CreateDirectory(targetDir);
            }

            // Re-use cached extracted file if size matches
            if (File.Exists(targetFile) && item.Size.HasValue && new FileInfo(targetFile).Length == item.Size.Value)
            {
                return targetFile;
            }

            await Task.Run(() =>
            {
                using var lease = ArchiveEntryLease.Open(item);
                using var outFs = new FileStream(targetFile, FileMode.Create, FileAccess.Write, FileShare.Read);
                lease.Stream.CopyTo(outFs);
            }, ct);

            return targetFile;
        }

        // Fallback: full path
        return item.FullPath;
    }

    public static async Task OpenFileDefaultAsync(ExplorerItem item, ExplorerService explorerService)
    {
        string localPath = await EnsureLocalFileAsync(item, explorerService);
        if (!File.Exists(localPath) && !Directory.Exists(localPath))
        {
            throw new FileNotFoundException("Target file could not be found or extracted", localPath);
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = localPath,
                UseShellExecute = true
            };
            Process.Start(psi);
        }
        catch (Win32Exception)
        {
            // If no application is associated with this file extension, fallback to Open With dialog
            await OpenFileWithDialogAsync(item, explorerService);
        }
    }

    public static async Task OpenFileWithDialogAsync(ExplorerItem item, ExplorerService explorerService)
    {
        string localPath = await EnsureLocalFileAsync(item, explorerService);
        if (!File.Exists(localPath))
        {
            throw new FileNotFoundException("Target file could not be found or extracted", localPath);
        }

        var psi = new ProcessStartInfo
        {
            FileName = "rundll32.exe",
            Arguments = $"shell32.dll,OpenAs_RunDLL \"{localPath}\"",
            UseShellExecute = true
        };
        Process.Start(psi);
    }

    public static void OpenContainingFolder(ExplorerItem item)
    {
        string? targetPath = item.IsVirtual ? item.ContainerPath : item.FullPath;
        if (string.IsNullOrEmpty(targetPath)) return;

        if (File.Exists(targetPath) || Directory.Exists(targetPath))
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"/select,\"{targetPath}\"",
                UseShellExecute = true
            });
        }
    }
}
