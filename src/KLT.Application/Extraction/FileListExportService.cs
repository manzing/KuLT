namespace KLT.Application.Extraction;

using System.IO;
using System.Text;
using KLT.Application.Tasks;
using NKXTool.Core;

public sealed class FileListExportService
{
    public async Task ExportFileListAsync(
        string archivePath,
        string destinationFilePath,
        bool isCsvFormat = false,
        IProgress<TaskProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(archivePath))
            throw new FileNotFoundException("Archive file not found", archivePath);

        string? dir = Path.GetDirectoryName(destinationFilePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        using var archive = NkxArchive.Open(archivePath);
        var entries = archive.Entries.ToList();
        int total = entries.Count;

        var sb = new StringBuilder();

        if (isCsvFormat)
        {
            sb.AppendLine("RelativePath,Name,Size,IsDirectory");
            int processed = 0;
            foreach (var entry in entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string relativePath = entry.RelativePath.Replace('\\', '/');
                string entryName = Path.GetFileName(entry.RelativePath);
                sb.AppendLine($"\"{EscapeCsv(relativePath)}\",\"{EscapeCsv(entryName)}\",{entry.Size},{entry.IsDirectory}");
                processed++;

                if (processed % 100 == 0 || processed == total)
                {
                    progress?.Report(new TaskProgress
                    {
                        ItemsProcessed = processed,
                        TotalItems = total,
                        CurrentItemName = entryName,
                        Message = $"Listing entries ({processed}/{total})..."
                    });
                }
            }
        }
        else
        {
            // nkxtool list plain-text style with header and aligned columns
            sb.AppendLine($"# Archive: {Path.GetFileName(archivePath)}");
            sb.AppendLine($"# Type: {archive.ArchiveType}");
            sb.AppendLine($"# Total entries: {total}");
            sb.AppendLine(new string('-', 80));

            int processed = 0;
            foreach (var entry in entries.OrderBy(e => e.RelativePath, StringComparer.OrdinalIgnoreCase))
            {
                cancellationToken.ThrowIfCancellationRequested();
                string relativePath = entry.RelativePath.Replace('\\', '/');
                string entryName = Path.GetFileName(entry.RelativePath);
                string typeTag = entry.IsDirectory ? "<DIR>" : FormatSize(entry.Size);
                sb.AppendLine($"{typeTag,-14} {relativePath}");
                processed++;

                if (processed % 100 == 0 || processed == total)
                {
                    progress?.Report(new TaskProgress
                    {
                        ItemsProcessed = processed,
                        TotalItems = total,
                        CurrentItemName = entryName,
                        Message = $"Listing entries ({processed}/{total})..."
                    });
                }
            }
        }

        await File.WriteAllTextAsync(destinationFilePath, sb.ToString(), Encoding.UTF8, cancellationToken);

        progress?.Report(new TaskProgress
        {
            ItemsProcessed = total,
            TotalItems = total,
            Message = $"Exported {total} entries to {Path.GetFileName(destinationFilePath)}"
        });
    }

    private static string EscapeCsv(string val) => val.Replace("\"", "\"\"");

    private static string FormatSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        return $"{bytes / (1024.0 * 1024.0):F2} MB";
    }
}
