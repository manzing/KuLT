namespace KLT.Application.Explorer;

/// <summary>
/// Maps a file extension to the kind shown in the explorer. Shared so the folder listing and the
/// recursive search classify files identically.
/// </summary>
internal static class FileKindDetector
{
    public static ItemKind Detect(string extension)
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
}
