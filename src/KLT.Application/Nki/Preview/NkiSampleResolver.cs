namespace KLT.Application.Nki.Preview;

public enum ResolvedSampleSourceKind
{
    Monolith,
    Disk,
    Archive
}

public sealed class ResolvedSample
{
    public string LogicalPath { get; init; } = string.Empty;
    public string SourceDescription { get; init; } = string.Empty;
    public string Extension { get; init; } = string.Empty;
    public ResolvedSampleSourceKind SourceKind { get; init; }
    public string SourceFilePath { get; init; } = string.Empty;
    public string RelativePath { get; init; } = string.Empty;
    public string? ArchiveRelativePath { get; init; }
    public long SizeBytes { get; init; }
    public Func<byte[]> ReadBytes { get; init; } = static () => [];
}

/// <summary>
/// Resolves a sample path extracted from an .nki in order:
/// 1) embedded monolith, 2) direct .nkx/.nkr path, 3) loose files on disk under LibraryRoot,
/// 4) fallback scan of all .nkx/.nkr archives under LibraryRoot (with lazy decryption).
/// </summary>
public sealed class NkiSampleResolver : IDisposable
{
    private readonly string _libraryRoot;
    private readonly NkiMonolithTable? _monolith;
    private readonly NkiKeyProvider _keyProvider;
    private readonly object _resolveLock = new();
    private readonly Dictionary<string, string[]> _looseFilesByName = new(StringComparer.OrdinalIgnoreCase);
    private bool _looseIndexed;
    private readonly Dictionary<string, SimpleNkxReader?> _archivesByPath = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<SimpleNkxReader> _archives = [];
    private bool _archivesIndexed;
    private byte[]? _resolvedKeystream;
    private bool _keystreamSearched;

    public string LibraryRoot => _libraryRoot;
    public int ArchiveCount { get { lock (_resolveLock) return _archivesByPath.Count; } }

    public NkiSampleResolver(string nkiPath, NkiMonolithTable? monolith, NkiKeyProvider keyProvider)
    {
        _monolith = monolith;
        _keyProvider = keyProvider;
        _libraryRoot = FindLibraryRoot(nkiPath);
    }

    public bool CanResolve(string? samplePath) => Resolve(samplePath) != null;

    public ResolvedSample? Resolve(string? samplePath)
    {
        lock (_resolveLock)
        {
            return ResolveCore(samplePath);
        }
    }

    private ResolvedSample? ResolveCore(string? samplePath)
    {
        if (string.IsNullOrWhiteSpace(samplePath))
            return null;

        string norm = samplePath.Replace('\\', '/').Replace('|', '/').TrimStart('/');
        string fileName = Path.GetFileName(norm);
        if (string.IsNullOrEmpty(fileName))
            return null;
        string ext = Path.GetExtension(fileName).ToLowerInvariant();

        // 1. Monolith embedded sample
        if (_monolith != null)
        {
            var hit = _monolith.Items.FirstOrDefault(i =>
                i.Filename.Replace('\\', '/').Replace('|', '/').EndsWith(norm, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(Path.GetFileName(i.Filename.Replace('|', '/')), fileName, StringComparison.OrdinalIgnoreCase));
            if (hit != null)
            {
                return new ResolvedSample
                {
                    LogicalPath = samplePath,
                    SourceDescription = $"monolith:{hit.Filename}",
                    Extension = ext,
                    SourceKind = ResolvedSampleSourceKind.Monolith,
                    SourceFilePath = _monolith.FilePath,
                    RelativePath = hit.Filename,
                    SizeBytes = hit.Size,
                    ReadBytes = () =>
                    {
                        using var fs = new FileStream(_monolith.FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                        fs.Seek(hit.Offset, SeekOrigin.Begin);
                        var buf = new byte[hit.Size];
                        fs.ReadExactly(buf);
                        return buf;
                    }
                };
            }
        }

        // 2. Direct archive reference inside path (e.g. "Samples/Spot/Basses.nkx/Basses_...ncw")
        var direct = TryResolveDirectArchive(samplePath, norm);
        if (direct != null)
            return direct;

        // 2b. Direct file path relative to library root (handles .nkr and non-indexed files in O(1))
        string directFile = Path.Combine(_libraryRoot, norm.Replace('/', Path.DirectorySeparatorChar));
        if (File.Exists(directFile))
        {
            string rel = Path.GetRelativePath(_libraryRoot, directFile);
            long size = 0;
            try { size = new FileInfo(directFile).Length; } catch { }
            return new ResolvedSample
            {
                LogicalPath = samplePath,
                SourceDescription = $"disk:{rel}",
                Extension = ext,
                SourceKind = ResolvedSampleSourceKind.Disk,
                SourceFilePath = directFile,
                RelativePath = rel,
                SizeBytes = size,
                ReadBytes = () => File.ReadAllBytes(directFile)
            };
        }

        // Skip full-library archive scan for non-audio companion/resource entries
        if (!ext.Equals(".ncw", StringComparison.OrdinalIgnoreCase) &&
            !ext.Equals(".wav", StringComparison.OrdinalIgnoreCase) &&
            !ext.Equals(".aif", StringComparison.OrdinalIgnoreCase) &&
            !ext.Equals(".aiff", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        // 3. Loose files on disk
        EnsureLooseIndexed();
        if (_looseFilesByName.TryGetValue(fileName, out var diskMatches) && diskMatches.Length > 0)
        {
            string picked = PickBestPathMatch(diskMatches, norm);
            string rel = Path.GetRelativePath(_libraryRoot, picked);
            long size = 0;
            try { size = new FileInfo(picked).Length; } catch { }
            return new ResolvedSample
            {
                LogicalPath = samplePath,
                SourceDescription = $"disk:{rel}",
                Extension = ext,
                SourceKind = ResolvedSampleSourceKind.Disk,
                SourceFilePath = picked,
                RelativePath = rel,
                SizeBytes = size,
                ReadBytes = () => File.ReadAllBytes(picked)
            };
        }

        // 4. Fallback: scan all .nkx / .nkr archives under library root
        EnsureArchivesIndexed();
        foreach (var archive in _archives)
        {
            var entry = archive.Find(norm);
            if (entry == null) continue;

            return MakeArchiveResolved(samplePath, archive, entry);
        }

        return null;
    }

    private ResolvedSample? TryResolveDirectArchive(string logicalPath, string norm)
    {
        var parts = norm.Split('/', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < parts.Length - 1; i++)
        {
            if (!parts[i].EndsWith(".nkx", StringComparison.OrdinalIgnoreCase) &&
                !parts[i].EndsWith(".nkr", StringComparison.OrdinalIgnoreCase))
                continue;

            string relArchive = string.Join(Path.DirectorySeparatorChar, parts[..(i + 1)]);
            string innerPath = string.Join("/", parts[(i + 1)..]);
            string fullArchivePath = Path.Combine(_libraryRoot, relArchive);

            if (!File.Exists(fullArchivePath))
            {
                string? parent = Path.GetDirectoryName(fullArchivePath);
                string archiveName = Path.GetFileName(fullArchivePath);
                if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent))
                {
                    var match = Directory.EnumerateFiles(parent, "*")
                        .FirstOrDefault(f => string.Equals(Path.GetFileName(f), archiveName, StringComparison.OrdinalIgnoreCase));
                    if (match != null) fullArchivePath = match;
                }
            }

            if (!File.Exists(fullArchivePath))
                return null;

            var reader = GetOrOpenArchive(fullArchivePath);
            if (reader == null) return null;

            var entry = reader.Find(innerPath);
            if (entry != null)
                return MakeArchiveResolved(logicalPath, reader, entry);
        }

        return null;
    }

    private ResolvedSample MakeArchiveResolved(string logicalPath, SimpleNkxReader archive, SimpleNkxEntry entry)
    {
        string archRel = Path.GetRelativePath(_libraryRoot, archive.FilePath);
        return new ResolvedSample
        {
            LogicalPath = logicalPath,
            SourceDescription = $"nkx:{Path.GetFileName(archive.FilePath)}::{entry.RelativePath}",
            Extension = Path.GetExtension(entry.RelativePath).ToLowerInvariant(),
            SourceKind = ResolvedSampleSourceKind.Archive,
            SourceFilePath = archive.FilePath,
            RelativePath = entry.RelativePath,
            ArchiveRelativePath = archRel,
            SizeBytes = entry.Size,
            ReadBytes = () =>
            {
                lock (_resolveLock)
                {
                    byte[]? ks = null;
                    if (entry.IsEncrypted && entry.KeyIndex > 0x1F)
                        ks = GetKeystreamForArchive(archive);
                    return archive.ReadEntryBytes(entry, ks);
                }
            }
        };
    }

    private SimpleNkxReader? GetOrOpenArchive(string fullPath)
    {
        if (_archivesByPath.TryGetValue(fullPath, out var existing))
            return existing;

        try
        {
            var reader = new SimpleNkxReader(fullPath);
            _archivesByPath[fullPath] = reader;
            _archives.Add(reader);
            return reader;
        }
        catch
        {
            _archivesByPath[fullPath] = null;
            return null;
        }
    }

    private byte[]? GetKeystreamForArchive(SimpleNkxReader archive)
    {
        if (_keystreamSearched && _resolvedKeystream != null)
        {
            if (archive.CanDecryptWithKeystream(_resolvedKeystream))
                return _resolvedKeystream;
        }

        _keystreamSearched = true;
        var candidates = _keyProvider.GetCandidateKeystreams(_libraryRoot);
        foreach (var c in candidates)
        {
            if (archive.CanDecryptWithKeystream(c.Keystream))
            {
                _resolvedKeystream = c.Keystream;
                return c.Keystream;
            }
        }

        return candidates.FirstOrDefault()?.Keystream;
    }

    private void EnsureLooseIndexed()
    {
        if (_looseIndexed) return;
        _looseIndexed = true;

        var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var f in Directory.EnumerateFiles(_libraryRoot, "*.*", SearchOption.AllDirectories))
            {
                string ext = Path.GetExtension(f);
                if (!ext.Equals(".ncw", StringComparison.OrdinalIgnoreCase) &&
                    !ext.Equals(".wav", StringComparison.OrdinalIgnoreCase) &&
                    !ext.Equals(".aif", StringComparison.OrdinalIgnoreCase) &&
                    !ext.Equals(".aiff", StringComparison.OrdinalIgnoreCase))
                    continue;

                string name = Path.GetFileName(f);
                if (!map.TryGetValue(name, out var list))
                {
                    list = new List<string>(1);
                    map[name] = list;
                }
                list.Add(f);
            }
        }
        catch
        {
        }

        foreach (var (k, v) in map)
            _looseFilesByName[k] = [.. v];
    }

    private void EnsureArchivesIndexed()
    {
        if (_archivesIndexed) return;
        _archivesIndexed = true;

        try
        {
            var archiveFiles = Directory.EnumerateFiles(_libraryRoot, "*.nkx", SearchOption.AllDirectories)
                .Concat(Directory.EnumerateFiles(_libraryRoot, "*.nkr", SearchOption.AllDirectories))
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase);

            foreach (var af in archiveFiles)
            {
                GetOrOpenArchive(af);
            }
        }
        catch
        {
        }
    }

    private static string PickBestPathMatch(string[] candidates, string targetNorm)
    {
        if (candidates.Length == 1) return candidates[0];
        var targetParts = targetNorm.Split('/', StringSplitOptions.RemoveEmptyEntries);
        string best = candidates[0];
        int bestScore = -1;

        foreach (var c in candidates)
        {
            var parts = c.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            int score = 0;
            int ti = targetParts.Length - 1;
            int ci = parts.Length - 1;
            while (ti >= 0 && ci >= 0 && string.Equals(targetParts[ti], parts[ci], StringComparison.OrdinalIgnoreCase))
            {
                score++;
                ti--;
                ci--;
            }
            if (score > bestScore)
            {
                bestScore = score;
                best = c;
            }
        }
        return best;
    }

    private static string FindLibraryRoot(string nkiPath)
    {
        string full = Path.GetFullPath(nkiPath);
        string? dir = Path.GetDirectoryName(full);
        if (string.IsNullOrEmpty(dir)) return ".";

        string? firstWithSamples = null;
        string? cur = dir;
        for (int i = 0; i < 8 && !string.IsNullOrEmpty(cur); i++)
        {
            try
            {
                if (Directory.GetFiles(cur, "*.nicnt").Length > 0)
                    return cur;

                bool hasSamples = Directory.Exists(Path.Combine(cur, "Samples")) ||
                                  Directory.Exists(Path.Combine(cur, "Data", "Samples"));
                bool hasInstruments = Directory.Exists(Path.Combine(cur, "Instruments"));
                if (hasSamples && hasInstruments)
                    return cur;
                if (hasSamples && firstWithSamples == null)
                    firstWithSamples = cur;
            }
            catch
            {
            }
            cur = Path.GetDirectoryName(cur);
        }

        if (firstWithSamples != null)
            return firstWithSamples;

        cur = dir;
        while (!string.IsNullOrEmpty(cur))
        {
            if (string.Equals(Path.GetFileName(cur), "Instruments", StringComparison.OrdinalIgnoreCase))
                return Path.GetDirectoryName(cur) ?? cur;
            cur = Path.GetDirectoryName(cur);
        }

        return dir;
    }

    public void Dispose()
    {
        lock (_resolveLock)
        {
            foreach (var a in _archives)
                a.Dispose();
            _archives.Clear();
            _archivesByPath.Clear();
        }
    }
}
