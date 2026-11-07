namespace KLT.Application.Inspector;

using System.Diagnostics;
using KLT.Application.Audio;
using KLT.Application.Explorer;
using KLT.Application.Nki;
using NKXTool.Core;
using NKXTool.Core.Common;

public static class InspectorService
{
    public static async Task<InspectorModel> InspectAsync(IReadOnlyList<ExplorerItem> selectedItems, ExplorerService explorerService)
    {
        return await Task.Run(() =>
        {
            if (selectedItems == null || selectedItems.Count == 0)
            {
                return InspectCurrentLocation(explorerService);
            }

            if (selectedItems.Count > 1)
            {
                return InspectMultiple(selectedItems);
            }

            return InspectSingle(selectedItems[0], explorerService);
        });
    }

    private static InspectorModel InspectCurrentLocation(ExplorerService explorer)
    {
        var loc = explorer.CurrentLocation;
        var model = new InspectorModel
        {
            Title = string.IsNullOrEmpty(loc.DiskPath) ? "This PC" : Path.GetFileName(loc.DiskPath),
            Subtitle = loc.DisplayPath,
            IconKey = loc.IsArchive ? "IconNkxArchive" : "IconFolder",
            Category = loc.IsArchive ? "Archive Container" : "Directory"
        };

        if (loc.IsArchive && explorer.CurrentArchive != null)
        {
            var arch = explorer.CurrentArchive;
            model.Properties.Add(new("Container Type", arch.ArchiveType.ToString()));
            model.Properties.Add(new("Total Entries", arch.Entries.Count.ToString("N0")));
            long totalUnpacked = arch.Entries.Where(e => !e.IsDirectory).Sum(e => e.Size);
            long totalPacked = arch.Entries.Where(e => !e.IsDirectory).Sum(e => e.PackedSize);
            model.Properties.Add(new("Unpacked Size", FormatBytes(totalUnpacked)));
            model.Properties.Add(new("Packed Size", FormatBytes(totalPacked)));
            int encrypted = arch.Entries.Count(e => e.IsEncrypted);
            if (encrypted > 0)
                model.Properties.Add(new("Encrypted Entries", $"{encrypted} (Protected)"));
        }
        else if (Directory.Exists(loc.DiskPath))
        {
            var dir = new DirectoryInfo(loc.DiskPath);
            model.Properties.Add(new("Full Path", dir.FullName));
            model.Properties.Add(new("Created", dir.CreationTime.ToString("g")));
            model.Properties.Add(new("Modified", dir.LastWriteTime.ToString("g")));
        }

        return model;
    }

    private static InspectorModel InspectMultiple(IReadOnlyList<ExplorerItem> items)
    {
        long totalBytes = 0;
        int audioCount = 0;
        int nkiCount = 0;
        int archiveCount = 0;
        int folderCount = 0;
        int otherCount = 0;

        foreach (var it in items)
        {
            if (it.Size.HasValue) totalBytes += it.Size.Value;

            switch (it.Kind)
            {
                case ItemKind.AudioFile: audioCount++; break;
                case ItemKind.NkiFile: nkiCount++; break;
                case ItemKind.NkxArchive or ItemKind.NkrArchive or ItemKind.NicntArchive or ItemKind.NksArchive:
                    archiveCount++; break;
                case ItemKind.Directory or ItemKind.VirtualDirectory:
                    folderCount++; break;
                default:
                    otherCount++; break;
            }
        }

        var model = new InspectorModel
        {
            Title = $"{items.Count} items selected",
            Subtitle = $"{FormatBytes(totalBytes)} total",
            IconKey = "IconSelection",
            Category = "Multiple Selection"
        };

        model.Properties.Add(new("Total Items", items.Count.ToString()));
        model.Properties.Add(new("Total Size", FormatBytes(totalBytes)));
        if (audioCount > 0) model.Properties.Add(new("Audio Samples", audioCount.ToString()));
        if (nkiCount > 0) model.Properties.Add(new("Instruments (NKI)", nkiCount.ToString()));
        if (archiveCount > 0) model.Properties.Add(new("Archives / Containers", archiveCount.ToString()));
        if (folderCount > 0) model.Properties.Add(new("Folders", folderCount.ToString()));
        if (otherCount > 0) model.Properties.Add(new("Other Files", otherCount.ToString()));

        return model;
    }

    private static InspectorModel InspectSingle(ExplorerItem item, ExplorerService explorerService)
    {
        var model = new InspectorModel
        {
            Title = item.Name,
            Subtitle = item.TypeDescription,
            IconKey = item.IconKey,
            Category = item.TypeDescription
        };

        if (item.Size.HasValue)
            model.Properties.Add(new("Size", FormatBytes(item.Size.Value)));

        if (item.PackedSize.HasValue && item.PackedSize.Value > 0 && item.PackedSize != item.Size)
            model.Properties.Add(new("Packed Size", FormatBytes(item.PackedSize.Value)));

        if (item.DateModified.HasValue)
            model.Properties.Add(new("Modified", item.DateModified.Value.ToString("g")));

        // 1. Audio Inspection
        if (item.Kind == ItemKind.AudioFile)
        {
            AudioMetadata? audio = null;
            if (item.IsVirtual && item.ArchiveEntry != null && explorerService.CurrentArchive != null)
            {
                try
                {
                    using var stream = explorerService.CurrentArchive.OpenEntryStream(item.ArchiveEntry);
                    audio = AudioInspector.InspectStream(stream, Path.GetExtension(item.Name));
                }
                catch { }
            }
            else if (!item.IsVirtual && File.Exists(item.FullPath))
            {
                audio = AudioInspector.InspectFile(item.FullPath);
            }

            if (audio != null)
            {
                return new InspectorModel
                {
                    Title = item.Name,
                    Subtitle = audio.FormattedSummary,
                    IconKey = item.IconKey,
                    Category = audio.Format,
                    Audio = audio,
                    Properties = new List<InspectorProperty>
                    {
                        new("Format", audio.Format),
                        new("Channels", audio.FormattedChannels),
                        new("Sample Rate", audio.FormattedSampleRate),
                        new("Bit Depth", $"{audio.BitsPerSample}-bit"),
                        new("Duration", audio.FormattedDuration),
                        new("Total Samples", audio.TotalSamples.ToString("N0")),
                        new("Signature", audio.SignatureLabel ?? (audio.RawSignatureHex != null ? $"Hex: {audio.RawSignatureHex}" : "Standard")),
                        new("Size", item.FormattedSize)
                    }
                };
            }
        }

        // 2. NKI Inspection
        if (item.Kind == ItemKind.NkiFile)
        {
            NkiMetadata? nki = null;
            if (item.IsVirtual && item.ArchiveEntry != null && explorerService.CurrentArchive != null)
            {
                try
                {
                    using var stream = explorerService.CurrentArchive.OpenEntryStream(item.ArchiveEntry);
                    nki = NkiInspector.Inspect(stream, item.Name);
                }
                catch { }
            }
            else if (!item.IsVirtual && File.Exists(item.FullPath))
            {
                nki = NkiInspector.Inspect(item.FullPath);
            }

            if (nki != null)
            {
                return new InspectorModel
                {
                    Title = item.Name,
                    Subtitle = nki.FormattedVersion,
                    IconKey = item.IconKey,
                    Category = "Kontakt Instrument",
                    Nki = nki,
                    Properties = new List<InspectorProperty>
                    {
                        new("Required Version", nki.FormattedVersion),
                        new("Detection Method", nki.DetectionMethod),
                        new("File Size", FormatBytes(nki.FileSizeBytes > 0 ? nki.FileSizeBytes : (item.Size ?? 0)))
                    }
                };
            }
        }

        // 3. Container Archive Inspection
        if (item.IsArchive && !item.IsVirtual && File.Exists(item.FullPath))
        {
            try
            {
                using var archive = NkxArchive.Open(item.FullPath);
                var props = new List<InspectorProperty>
                {
                    new("Container Format", archive.ArchiveType.ToString()),
                    new("Total Entries", archive.Entries.Count.ToString("N0"))
                };

                long unpackedTotal = archive.Entries.Where(e => !e.IsDirectory).Sum(e => e.Size);
                long packedTotal = archive.Entries.Where(e => !e.IsDirectory).Sum(e => e.PackedSize);
                props.Add(new("Total Data Size", FormatBytes(unpackedTotal)));
                props.Add(new("Archive Size", FormatBytes(new FileInfo(item.FullPath).Length)));

                int encryptedCount = archive.Entries.Count(e => e.IsEncrypted);
                props.Add(new("Encrypted Entries", encryptedCount > 0 ? $"{encryptedCount} (Protected)" : "None (Plain)"));

                // Si l'archive contient un wallpaper (notamment NICNT ou NKR), tenter de le charger en miniature
                byte[]? previewBytes = null;
                var wallpaperEntry = archive.Entries.FirstOrDefault(e =>
                    e.RelativePath.EndsWith("wallpaper.png", StringComparison.OrdinalIgnoreCase) ||
                    e.RelativePath.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
                    e.RelativePath.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase));

                if (wallpaperEntry != null)
                {
                    try
                    {
                        using var s = archive.OpenEntryStream(wallpaperEntry);
                        using var ms = new MemoryStream();
                        s.CopyTo(ms);
                        previewBytes = ms.ToArray();
                        props.Add(new("Embedded Artwork", Path.GetFileName(wallpaperEntry.RelativePath)));
                    }
                    catch { }
                }

                return new InspectorModel
                {
                    Title = item.Name,
                    Subtitle = $"{archive.ArchiveType} • {archive.Entries.Count:N0} files",
                    IconKey = item.IconKey,
                    Category = "Container Archive",
                    Properties = props,
                    PreviewImageData = previewBytes
                };
            }
            catch (Exception ex)
            {
                model.Properties.Add(new("Archive Status", $"Error opening: {ex.Message}"));
            }
        }

        // 4. Image file inspection (standalone or virtual)
        if (item.Kind == ItemKind.ImageFile)
        {
            byte[]? imageBytes = null;
            if (item.IsVirtual && item.ArchiveEntry != null && explorerService.CurrentArchive != null)
            {
                try
                {
                    using var s = explorerService.CurrentArchive.OpenEntryStream(item.ArchiveEntry);
                    using var ms = new MemoryStream();
                    s.CopyTo(ms);
                    imageBytes = ms.ToArray();
                }
                catch { }
            }
            else if (!item.IsVirtual && File.Exists(item.FullPath))
            {
                try
                {
                    imageBytes = File.ReadAllBytes(item.FullPath);
                }
                catch { }
            }

            return new InspectorModel
            {
                Title = item.Name,
                Subtitle = "Image Resource",
                IconKey = item.IconKey,
                Category = "Image",
                Properties = model.Properties,
                PreviewImageData = imageBytes
            };
        }

        return model;
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes < 0) return "0 B";
        string[] suffixes = { "B", "KB", "MB", "GB", "TB" };
        int counter = 0;
        decimal number = bytes;
        while (Math.Round(number / 1024) >= 1 && counter < suffixes.Length - 1)
        {
            number /= 1024;
            counter++;
        }
        return $"{number:0.##} {suffixes[counter]}";
    }
}
