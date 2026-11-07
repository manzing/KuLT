namespace KLT.Application.Explorer;

public sealed record NavigationLocation
{
    /// <summary>
    /// Chemin physique sur le disque Windows (dossier ou fichier archive).
    /// </summary>
    public string DiskPath { get; init; } = string.Empty;

    /// <summary>
    /// Sous-chemin relatif à l'intérieur de l'archive (ex: "Samples/Piano"), ou vide si navigation sur disque physique.
    /// </summary>
    public string VirtualSubPath { get; init; } = string.Empty;

    public bool IsArchive => !string.IsNullOrEmpty(VirtualSubPath) || IsArchiveFilePath(DiskPath);

    public string DisplayPath
    {
        get
        {
            if (string.IsNullOrEmpty(VirtualSubPath))
                return DiskPath;

            return $"{DiskPath} ▸ {VirtualSubPath.Replace('/', '▸').Trim(' ', '▸')}";
        }
    }

    public static bool IsArchiveFilePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        string ext = Path.GetExtension(path).ToLowerInvariant();
        return ext is ".nkx" or ".nkr" or ".nicnt" or ".nks";
    }

    public NavigationLocation GetParent()
    {
        if (!string.IsNullOrEmpty(VirtualSubPath))
        {
            var parts = VirtualSubPath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length <= 1)
            {
                // Revenir à la racine du conteneur archive
                return new NavigationLocation { DiskPath = DiskPath, VirtualSubPath = string.Empty };
            }

            string parentVirtual = string.Join('/', parts.Take(parts.Length - 1));
            return new NavigationLocation { DiskPath = DiskPath, VirtualSubPath = parentVirtual };
        }

        string? parentDisk = Path.GetDirectoryName(DiskPath);
        return new NavigationLocation
        {
            DiskPath = string.IsNullOrEmpty(parentDisk) ? DiskPath : parentDisk,
            VirtualSubPath = string.Empty
        };
    }
}
