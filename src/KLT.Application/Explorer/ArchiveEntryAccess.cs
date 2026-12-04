namespace KLT.Application.Explorer;

using System.IO;
using System.Linq;
using NKXTool.Core;
using NKXTool.Core.Common;

/// <summary>
/// Opens one archive entry from its own container file, with a dedicated reader.
/// Reading through <see cref="ExplorerService.CurrentArchive"/> would be wrong: that handle is the
/// navigation cache, it is replaced (and disposed) whenever the user navigates, and it is not
/// guaranteed to be the container the item came from. A dedicated reader also keeps concurrent
/// inspections and audio previews from sharing one non thread-safe file stream.
/// </summary>
public sealed class ArchiveEntryLease : IDisposable
{
    private readonly IArchiveReader _archive;

    private ArchiveEntryLease(IArchiveReader archive, Stream stream)
    {
        _archive = archive;
        Stream = stream;
    }

    public Stream Stream { get; }

    public static ArchiveEntryLease Open(ExplorerItem item)
    {
        ArgumentNullException.ThrowIfNull(item);

        string container = item.ContainerPath ?? string.Empty;
        if (string.IsNullOrWhiteSpace(container))
            throw new InvalidOperationException($"Item '{item.Name}' has no container path.");

        string relativePath = !string.IsNullOrEmpty(item.VirtualPath)
            ? item.VirtualPath
            : item.ArchiveEntry?.RelativePath ?? string.Empty;

        if (string.IsNullOrEmpty(relativePath))
            throw new InvalidOperationException($"Item '{item.Name}' is not an archive entry.");

        var archive = NkxArchive.Open(container);
        try
        {
            // ArchiveEntry carries the payload offset and sizes, so the entry is resolved by name
            // rather than by holding a reference to the reader that listed it.
            string wanted = relativePath.Replace('\\', '/');
            var entry = archive.Entries.FirstOrDefault(e =>
                !e.IsDirectory &&
                string.Equals(e.RelativePath.Replace('\\', '/'), wanted, StringComparison.OrdinalIgnoreCase));

            if (entry == null)
                throw new FileNotFoundException(
                    $"Entry '{relativePath}' was not found in '{Path.GetFileName(container)}'.",
                    relativePath);

            return new ArchiveEntryLease(archive, archive.OpenEntryStream(entry));
        }
        catch
        {
            archive.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        Stream.Dispose();
        _archive.Dispose();
    }
}
