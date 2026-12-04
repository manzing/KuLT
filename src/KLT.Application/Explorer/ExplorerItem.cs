namespace KLT.Application.Explorer;

using NKXTool.Core.Common;

public sealed class ExplorerItem
{
    public required string Name { get; init; }
    public required string FullPath { get; init; }
    public string VirtualPath { get; init; } = string.Empty;
    public required ItemKind Kind { get; init; }
    public long? Size { get; init; }
    public long? PackedSize { get; init; }
    public DateTime? DateModified { get; init; }
    public bool IsDirectory { get; init; }
    public bool IsArchive { get; init; }
    public bool IsVirtual { get; init; }
    public ArchiveEntry? ArchiveEntry { get; init; }
    public string? ContainerPath { get; init; }
    public string? AudioSummary { get; set; }

    public string FormattedSize => Size.HasValue ? FormatBytes(Size.Value) : string.Empty;
    public string FormattedPackedSize => PackedSize.HasValue ? FormatBytes(PackedSize.Value) : string.Empty;

    // The grid shows formatted strings ("1,2 Mo"), which sort alphabetically. These numeric keys
    // keep the "Size" and "Packed" columns in real byte order, with unknown sizes first.
    public long SizeSortKey => Size ?? -1;
    public long PackedSizeSortKey => PackedSize ?? -1;

    /// <summary>Folder shown in the "Location" column of recursive search results.</summary>
    public string LocationDescription
    {
        get
        {
            try
            {
                return Path.GetDirectoryName(FullPath) ?? FullPath;
            }
            catch
            {
                return string.Empty;
            }
        }
    }

    public string TypeDescription => Kind switch
    {
        ItemKind.Drive => "Drive",
        ItemKind.Directory => "Folder",
        ItemKind.VirtualDirectory => "Archive Folder",
        ItemKind.NkxArchive => "Kontakt NKX Archive",
        ItemKind.NkrArchive => "Kontakt NKR Resource Container",
        ItemKind.NicntArchive => "Kontakt NICNT Monolith Container",
        ItemKind.NksArchive => "Kontakt Legacy NKS Container",
        ItemKind.AudioFile => Path.GetExtension(Name).ToUpperInvariant().TrimStart('.') + " Audio",
        ItemKind.NkiFile => "Kontakt Instrument (.nki)",
        ItemKind.ImageFile => "Image (" + Path.GetExtension(Name).ToUpperInvariant().TrimStart('.') + ")",
        _ => Path.GetExtension(Name).ToUpperInvariant().TrimStart('.') + " File"
    };

    public string IconKey => Kind switch
    {
        ItemKind.Drive => "IconDrive",
        ItemKind.Directory => "IconFolder",
        ItemKind.VirtualDirectory => "IconVirtualFolder",
        ItemKind.NkxArchive => "IconNkxArchive",
        ItemKind.NkrArchive => "IconNkrArchive",
        ItemKind.NicntArchive => "IconNicntArchive",
        ItemKind.NksArchive => "IconNksArchive",
        ItemKind.AudioFile => "IconAudio",
        ItemKind.NkiFile => "IconInstrument",
        ItemKind.ImageFile => "IconImage",
        _ => "IconFile"
    };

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
