namespace KLT.Application.Common;

using System.IO;

public static class PathSafety
{
    /// <summary>
    /// True when <paramref name="candidatePath"/> resolves to a location inside
    /// <paramref name="rootDirectory"/>. Entry names coming from an archive are not trusted:
    /// ".." is not a forbidden Windows character, so ArchivePathCodec keeps it untouched.
    /// </summary>
    public static bool IsWithin(string rootDirectory, string candidatePath)
    {
        if (string.IsNullOrWhiteSpace(rootDirectory) || string.IsNullOrWhiteSpace(candidatePath))
            return false;

        try
        {
            string root = Path.GetFullPath(rootDirectory);
            string full = Path.GetFullPath(candidatePath);

            if (!root.EndsWith(Path.DirectorySeparatorChar))
                root += Path.DirectorySeparatorChar;

            // The trailing separator keeps a sibling folder such as "C:\lib2" out of "C:\lib".
            return full.StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }
}
