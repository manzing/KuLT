namespace KLT.Application.Explorer;

using System.Diagnostics;

public sealed class RecursiveSearchResult
{
    public required IReadOnlyList<ExplorerItem> Items { get; init; }
    public bool IsTruncated { get; init; }
    public int FoldersVisited { get; init; }

    public static RecursiveSearchResult Empty { get; } = new()
    {
        Items = Array.Empty<ExplorerItem>(),
        IsTruncated = false,
        FoldersVisited = 0
    };
}

/// <summary>
/// Walks a folder tree looking for names that contain the query. The walk is manual and
/// guarded per folder: <see cref="SearchOption.AllDirectories"/> aborts the whole enumeration on
/// the first folder it may not read (System Volume Information, another user's profile, a
/// disconnected network share), which would silently hide the rest of the tree.
/// </summary>
public static class RecursiveSearchService
{
    public const int DefaultMaxResults = 5000;

    public static Task<RecursiveSearchResult> SearchAsync(
        string rootPath,
        string query,
        int maxResults = DefaultMaxResults,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() => Search(rootPath, query, maxResults, progress, cancellationToken), cancellationToken);
    }

    public static RecursiveSearchResult Search(
        string rootPath,
        string query,
        int maxResults = DefaultMaxResults,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        string needle = (query ?? string.Empty).Trim();
        if (needle.Length == 0 || string.IsNullOrWhiteSpace(rootPath) || !Directory.Exists(rootPath))
        {
            return RecursiveSearchResult.Empty;
        }

        var results = new List<ExplorerItem>();
        var pending = new Stack<string>();
        int foldersVisited = 0;
        bool truncated = false;

        try
        {
            pending.Push(Path.GetFullPath(rootPath));
        }
        catch
        {
            return RecursiveSearchResult.Empty;
        }

        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string current = pending.Pop();
            foldersVisited++;

            if (progress != null && foldersVisited % 25 == 0)
            {
                progress.Report(results.Count);
            }

            foreach (var child in ReadChildren(current))
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    bool isDirectory = (child.Attributes & FileAttributes.Directory) != 0;
                    bool shouldSkip = (child.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0
                                      || (child.Attributes & FileAttributes.ReparsePoint) != 0;

                    if (isDirectory)
                    {
                        // Never follow links or junctions: they can loop or leave the chosen tree.
                        if (shouldSkip) continue;

                        pending.Push(child.FullName);

                        if (child.Name.Contains(needle, StringComparison.OrdinalIgnoreCase))
                        {
                            results.Add(new ExplorerItem
                            {
                                Name = child.Name,
                                FullPath = child.FullName,
                                Kind = ItemKind.Directory,
                                IsDirectory = true,
                                DateModified = child.LastWriteTime
                            });
                        }

                        continue;
                    }

                    if (shouldSkip) continue;
                    if (!child.Name.Contains(needle, StringComparison.OrdinalIgnoreCase)) continue;

                    var file = (FileInfo)child;
                    var kind = FileKindDetector.Detect(file.Extension);
                    results.Add(new ExplorerItem
                    {
                        Name = file.Name,
                        FullPath = file.FullName,
                        Kind = kind,
                        Size = file.Length,
                        IsDirectory = false,
                        IsArchive = kind is ItemKind.NkxArchive or ItemKind.NkrArchive or ItemKind.NicntArchive or ItemKind.NksArchive,
                        DateModified = file.LastWriteTime
                    });
                }
                catch (Exception ex)
                {
                    // A single unreadable entry must not stop the search.
                    Trace.WriteLine($"Recursive search skipped '{child.FullName}': {ex.Message}");
                }

                if (results.Count >= maxResults)
                {
                    truncated = true;
                    break;
                }
            }

            if (truncated) break;
        }

        return new RecursiveSearchResult
        {
            Items = results,
            IsTruncated = truncated,
            FoldersVisited = foldersVisited
        };
    }

    private static List<FileSystemInfo> ReadChildren(string directory)
    {
        var children = new List<FileSystemInfo>();

        try
        {
            // AddRange keeps whatever was read before the enumeration failed half-way through.
            children.AddRange(new DirectoryInfo(directory).EnumerateFileSystemInfos());
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"Recursive search could not read '{directory}': {ex.Message}");
        }

        return children;
    }
}
