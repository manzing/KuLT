namespace KLT.Application.Explorer;

using System.Diagnostics;
using NKXTool.Core;
using NKXTool.Core.Common;

public sealed class ExplorerService : IDisposable
{
    private IArchiveReader? _cachedArchive;
    private string? _cachedArchivePath;

    public NavigationLocation CurrentLocation { get; private set; } = new();

    private readonly Stack<NavigationLocation> _backHistory = new();
    private readonly Stack<NavigationLocation> _forwardHistory = new();

    public bool CanGoBack => _backHistory.Count > 0;
    public bool CanGoForward => _forwardHistory.Count > 0;
    public bool CanGoUp => !string.IsNullOrEmpty(CurrentLocation.DiskPath);

    public event Action? LocationChanged;

    public IArchiveReader? CurrentArchive => _cachedArchive;

    public void NavigateTo(NavigationLocation location, bool recordHistory = true)
    {
        if (recordHistory && !string.IsNullOrEmpty(CurrentLocation.DiskPath))
        {
            _backHistory.Push(CurrentLocation);
            _forwardHistory.Clear();
        }

        CurrentLocation = location;
        LocationChanged?.Invoke();
    }

    public bool GoBack()
    {
        if (!CanGoBack) return false;
        _forwardHistory.Push(CurrentLocation);
        CurrentLocation = _backHistory.Pop();
        LocationChanged?.Invoke();
        return true;
    }

    public bool GoForward()
    {
        if (!CanGoForward) return false;
        _backHistory.Push(CurrentLocation);
        CurrentLocation = _forwardHistory.Pop();
        LocationChanged?.Invoke();
        return true;
    }

    public bool GoUp()
    {
        if (!CanGoUp) return false;
        var parent = CurrentLocation.GetParent();
        if (parent == CurrentLocation) return false;
        NavigateTo(parent);
        return true;
    }

    public Task<IReadOnlyList<ExplorerItem>> GetCurrentItemsAsync()
    {
        return Task.Run<IReadOnlyList<ExplorerItem>>(() =>
        {
            var loc = CurrentLocation;
            if (string.IsNullOrWhiteSpace(loc.DiskPath))
            {
                return GetDrivesList();
            }

            if (NavigationLocation.IsArchiveFilePath(loc.DiskPath))
            {
                return GetArchiveItems(loc.DiskPath, loc.VirtualSubPath);
            }

            if (Directory.Exists(loc.DiskPath))
            {
                return GetDirectoryItems(loc.DiskPath);
            }

            return Array.Empty<ExplorerItem>();
        });
    }

    public IReadOnlyList<BreadcrumbItem> GetBreadcrumbs()
    {
        var result = new List<BreadcrumbItem>();
        var loc = CurrentLocation;

        if (string.IsNullOrWhiteSpace(loc.DiskPath))
        {
            result.Add(new BreadcrumbItem
            {
                Label = "This PC",
                TargetLocation = new NavigationLocation(),
                IsCurrent = true
            });
            return result;
        }

        // 1. Root / This PC
        result.Add(new BreadcrumbItem
        {
            Label = "This PC",
            TargetLocation = new NavigationLocation(),
            IsCurrent = false
        });

        // 2. Drive / Directory hierarchy (drive letters and UNC shares: \\server\share\...)
        string fullDisk;
        try
        {
            fullDisk = Path.GetFullPath(loc.DiskPath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            result.Add(new BreadcrumbItem
            {
                Label = loc.DiskPath,
                TargetLocation = loc,
                IsCurrent = true
            });
            return result;
        }

        bool isUncRoot = fullDisk.StartsWith(@"\\", StringComparison.Ordinal);
        string[] diskParts = fullDisk.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);

        string accumulatedDisk = string.Empty;
        for (int i = 0; i < diskParts.Length; i++)
        {
            if (i == 0 && isUncRoot)
            {
                // A UNC path has no drive letter: the first segment is the server, the second the share.
                accumulatedDisk = @"\\" + diskParts[0] + Path.DirectorySeparatorChar;
            }
            else if (i == 0 && fullDisk.Contains(':'))
            {
                accumulatedDisk = diskParts[0] + Path.DirectorySeparatorChar;
            }
            else
            {
                accumulatedDisk = Path.Combine(accumulatedDisk, diskParts[i]);
            }

            bool isLastDiskPart = (i == diskParts.Length - 1);
            bool isArchiveFile = isLastDiskPart && NavigationLocation.IsArchiveFilePath(accumulatedDisk);

            result.Add(new BreadcrumbItem
            {
                Label = diskParts[i],
                TargetLocation = new NavigationLocation { DiskPath = accumulatedDisk, VirtualSubPath = string.Empty },
                IsArchive = isArchiveFile,
                IsCurrent = isLastDiskPart && string.IsNullOrEmpty(loc.VirtualSubPath)
            });
        }

        // 3. Virtual subpath parts inside archive
        if (!string.IsNullOrEmpty(loc.VirtualSubPath))
        {
            var virtParts = loc.VirtualSubPath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            string accumulatedVirt = string.Empty;

            for (int i = 0; i < virtParts.Length; i++)
            {
                accumulatedVirt = string.IsNullOrEmpty(accumulatedVirt) ? virtParts[i] : $"{accumulatedVirt}/{virtParts[i]}";
                bool isLastVirt = (i == virtParts.Length - 1);

                result.Add(new BreadcrumbItem
                {
                    Label = virtParts[i],
                    TargetLocation = new NavigationLocation { DiskPath = loc.DiskPath, VirtualSubPath = accumulatedVirt },
                    IsArchive = false,
                    IsVirtual = true,
                    IsCurrent = isLastVirt
                });
            }
        }

        return result;
    }

    private IReadOnlyList<ExplorerItem> GetDrivesList()
    {
        var list = new List<ExplorerItem>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            if (!drive.IsReady) continue;
            string label = string.IsNullOrWhiteSpace(drive.VolumeLabel) ? drive.Name : $"{drive.VolumeLabel} ({drive.Name.TrimEnd('\\')})";
            list.Add(new ExplorerItem
            {
                Name = label,
                FullPath = drive.RootDirectory.FullName,
                Kind = ItemKind.Drive,
                IsDirectory = true,
                Size = drive.TotalSize,
                PackedSize = drive.AvailableFreeSpace
            });
        }
        return list;
    }

    private IReadOnlyList<ExplorerItem> GetDirectoryItems(string dirPath)
    {
        var list = new List<ExplorerItem>();

        try
        {
            var dirInfo = new DirectoryInfo(dirPath);

            // Subdirectories
            foreach (var subDir in dirInfo.GetDirectories())
            {
                if ((subDir.Attributes & FileAttributes.Hidden) != 0) continue;
                list.Add(new ExplorerItem
                {
                    Name = subDir.Name,
                    FullPath = subDir.FullName,
                    Kind = ItemKind.Directory,
                    IsDirectory = true,
                    DateModified = subDir.LastWriteTime
                });
            }

            // Files
            foreach (var file in dirInfo.GetFiles())
            {
                if ((file.Attributes & FileAttributes.Hidden) != 0) continue;
                var kind = DetectFileKind(file.Extension);
                list.Add(new ExplorerItem
                {
                    Name = file.Name,
                    FullPath = file.FullName,
                    Kind = kind,
                    Size = file.Length,
                    IsDirectory = false,
                    IsArchive = (kind is ItemKind.NkxArchive or ItemKind.NkrArchive or ItemKind.NicntArchive or ItemKind.NksArchive),
                    DateModified = file.LastWriteTime
                });
            }
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"Error reading directory {dirPath}: {ex.Message}");
        }

        return list;
    }

    private IReadOnlyList<ExplorerItem> GetArchiveItems(string archivePath, string virtualSubPath)
    {
        var list = new List<ExplorerItem>();

        try
        {
            var archive = EnsureArchiveOpen(archivePath);
            if (archive == null) return list;

            string normalizedSubPath = virtualSubPath.Trim().Replace('\\', '/').Trim('/');
            if (!string.IsNullOrEmpty(normalizedSubPath))
                normalizedSubPath += "/";

            var distinctVirtualDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var entry in archive.Entries)
            {
                if (entry.IsDirectory) continue;

                string entryPath = entry.RelativePath.Replace('\\', '/');

                if (string.IsNullOrEmpty(normalizedSubPath))
                {
                    // Root of archive
                    int slashIdx = entryPath.IndexOf('/');
                    if (slashIdx >= 0)
                    {
                        string dirName = entryPath.Substring(0, slashIdx);
                        if (distinctVirtualDirs.Add(dirName))
                        {
                            list.Add(new ExplorerItem
                            {
                                Name = dirName,
                                FullPath = $"{archivePath}://{dirName}",
                                VirtualPath = dirName,
                                Kind = ItemKind.VirtualDirectory,
                                IsDirectory = true,
                                IsVirtual = true,
                                ContainerPath = archivePath
                            });
                        }
                    }
                    else
                    {
                        list.Add(CreateArchiveEntryItem(archivePath, entry, entryPath));
                    }
                }
                else
                {
                    // Inside subfolder
                    if (entryPath.StartsWith(normalizedSubPath, StringComparison.OrdinalIgnoreCase))
                    {
                        string remainder = entryPath.Substring(normalizedSubPath.Length);
                        int slashIdx = remainder.IndexOf('/');
                        if (slashIdx >= 0)
                        {
                            string dirName = remainder.Substring(0, slashIdx);
                            if (distinctVirtualDirs.Add(dirName))
                            {
                                string targetVirtual = $"{normalizedSubPath}{dirName}";
                                list.Add(new ExplorerItem
                                {
                                    Name = dirName,
                                    FullPath = $"{archivePath}://{targetVirtual}",
                                    VirtualPath = targetVirtual,
                                    Kind = ItemKind.VirtualDirectory,
                                    IsDirectory = true,
                                    IsVirtual = true,
                                    ContainerPath = archivePath
                                });
                            }
                        }
                        else
                        {
                            list.Add(CreateArchiveEntryItem(archivePath, entry, remainder));
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"Error reading archive {archivePath}: {ex.Message}");
        }

        return list;
    }

    private ExplorerItem CreateArchiveEntryItem(string archivePath, ArchiveEntry entry, string displayName)
    {
        string ext = Path.GetExtension(entry.RelativePath);
        var kind = DetectFileKind(ext);

        return new ExplorerItem
        {
            Name = displayName,
            FullPath = $"{archivePath}://{entry.RelativePath}",
            VirtualPath = entry.RelativePath,
            Kind = kind,
            Size = entry.Size,
            PackedSize = entry.PackedSize,
            IsDirectory = false,
            IsVirtual = true,
            ArchiveEntry = entry,
            ContainerPath = archivePath
        };
    }

    private IArchiveReader? EnsureArchiveOpen(string archivePath)
    {
        if (_cachedArchive != null && string.Equals(_cachedArchivePath, archivePath, StringComparison.OrdinalIgnoreCase))
        {
            return _cachedArchive;
        }

        _cachedArchive?.Dispose();
        _cachedArchive = null;
        _cachedArchivePath = null;

        if (File.Exists(archivePath))
        {
            _cachedArchive = NkxArchive.Open(archivePath);
            _cachedArchivePath = archivePath;
        }

        return _cachedArchive;
    }

    private static ItemKind DetectFileKind(string extension)
    {
        string ext = extension.ToLowerInvariant();
        return ext switch
        {
            ".nkx" => ItemKind.NkxArchive,
            ".nkr" => ItemKind.NkrArchive,
            ".nicnt" => ItemKind.NicntArchive,
            ".nks" => ItemKind.NksArchive,
            ".ncw" or ".wav" or ".flac" or ".aif" or ".aiff" or ".mp3" or ".m4a" or ".ogg" => ItemKind.AudioFile,
            ".nki" or ".nkm" => ItemKind.NkiFile,
            ".png" or ".jpg" or ".jpeg" or ".bmp" or ".tga" => ItemKind.ImageFile,
            _ => ItemKind.OtherFile
        };
    }

    public void Dispose()
    {
        _cachedArchive?.Dispose();
        _cachedArchive = null;
    }
}
