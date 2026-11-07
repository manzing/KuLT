namespace KLT.Application.Extraction;

public sealed class ArchiveExtractionOptions
{
    public string DestinationFolder { get; set; } = string.Empty;
    public bool ExtractEachArchiveToOwnFolder { get; set; } = true;
    public bool IncludeSubfoldersOnDisk { get; set; } = false;
    public CollisionPolicy CollisionPolicy { get; set; } = CollisionPolicy.Overwrite;

    /// <summary>
    /// Target audio format for decoded samples (Original, WAV 24, WAV 16 dithered, FLAC).
    /// </summary>
    public Audio.AudioExportFormat AudioFormat { get; set; } = Audio.AudioExportFormat.Original;

    /// <summary>
    /// ReSampler dither profile (0 to 15, default 6) applied when converting to 16-bit PCM.
    /// </summary>
    public int DitherProfile { get; set; } = 6;

    /// <summary>
    /// Optional selective extraction filter: specific relative paths to extract from the archive.
    /// If null or empty, extracts all entries.
    /// </summary>
    public HashSet<string>? SelectedInternalEntries { get; set; }
}
