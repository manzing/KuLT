using System.Text.RegularExpressions;
using NKXTool.Core.Cryptography;

namespace KLT.Application.Nki.Preview;

public sealed record KeystreamCandidate(string Source, byte[] Keystream);

/// <summary>
/// Resolves HU/JDX keys and 64 KB keystreams for a Kontakt library from nearby .nicnt files,
/// the Windows registry, and NKXTool.Core's nklibs.db database.
/// </summary>
public sealed class NkiKeyProvider
{
    private const int NicntScanBytes = 256 * 1024;
    private static readonly Regex JdxRegex = new(@"<JDX>\s*([0-9A-Fa-f]{64})\s*</JDX>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex HuRegex = new(@"<HU>\s*([0-9A-Fa-f]{32})\s*</HU>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex SnpidRegex = new(@"<SNPID>\s*([^<\r\n]+?)\s*</SNPID>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex RegKeyRegex = new(@"<RegKey>\s*([^<\r\n]+?)\s*</RegKey>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly Dictionary<string, byte[]> _keystreamCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly NkxKeyDatabase? _explicitDatabase;
    private NkxKeyDatabase? _loadedDatabase;
    private DateTime? _dbLastWriteUtc;
    private string? _loadedDbPath;
    private readonly object _dbGate = new();

    public NkiKeyProvider(NkxKeyDatabase? keyDatabase = null)
    {
        _explicitDatabase = keyDatabase;
    }

    /// <summary>
    /// Creates a provider loading nklibs.db if available beside the app or archive, otherwise empty.
    /// </summary>
    public static NkiKeyProvider CreateDefault(string? archiveOrNkiPath = null)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(archiveOrNkiPath))
            {
                var db = NkxKeyDatabase.LoadForArchive(archiveOrNkiPath);
                if (db.Count > 0)
                    return new NkiKeyProvider(db);
            }

            string defaultPath = NkxKeyDatabase.ResolveDefaultDbPath();
            if (File.Exists(defaultPath))
                return new NkiKeyProvider(NkxKeyDatabase.Load(defaultPath));
        }
        catch
        {
            // Fall through to empty provider.
        }

        return new NkiKeyProvider();
    }

    private NkxKeyDatabase GetKeyDatabase(string? probePath)
    {
        lock (_dbGate)
        {
            if (_explicitDatabase != null)
                return _explicitDatabase;

            string path = NkxKeyDatabase.ResolveDefaultDbPath();
            DateTime? mtime = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : null;
            if (_loadedDatabase == null || _loadedDbPath != path || mtime != _dbLastWriteUtc)
            {
                _loadedDatabase = !string.IsNullOrWhiteSpace(probePath)
                    ? NkxKeyDatabase.LoadForArchive(probePath)
                    : NkxKeyDatabase.Load(path);
                _loadedDbPath = path;
                _dbLastWriteUtc = mtime;
            }
            return _loadedDatabase;
        }
    }

    public List<KeystreamCandidate> GetCandidateKeystreams(string path)
    {
        var results = new List<KeystreamCandidate>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void TryAdd(string source, string? jdxHex, string? huHex)
        {
            if (string.IsNullOrWhiteSpace(jdxHex) || string.IsNullOrWhiteSpace(huHex))
                return;
            string cacheKey = $"{jdxHex.Trim().ToUpperInvariant()}|{huHex.Trim().ToUpperInvariant()}";
            if (!seen.Add(cacheKey))
                return;

            if (!_keystreamCache.TryGetValue(cacheKey, out var ks))
            {
                try
                {
                    ks = NkxKeystream.CreateKeystream(
                        Convert.FromHexString(jdxHex.Trim()),
                        Convert.FromHexString(huHex.Trim()));
                    _keystreamCache[cacheKey] = ks;
                }
                catch
                {
                    return;
                }
            }

            results.Add(new KeystreamCandidate(source, ks));
        }

        string? startDir = Directory.Exists(path) ? path : Path.GetDirectoryName(Path.GetFullPath(path));

        // 1. Nearby .nicnt files + registry + nklibs.db (walk up to 5 levels)
        var nkDb = GetKeyDatabase(path);
        var folderNames = new List<string>();
        string? cur = startDir;
        for (int level = 0; level < 5 && !string.IsNullOrEmpty(cur); level++)
        {
            string[] nicnts;
            try
            {
                nicnts = Directory.GetFiles(cur, "*.nicnt");
            }
            catch
            {
                nicnts = [];
            }

            foreach (var nicnt in nicnts)
            {
                var info = TryReadNicnt(nicnt);
                if (info == null) continue;

                TryAdd($"NICNT:{Path.GetFileName(nicnt)}", info.JdxHex, info.HuHex);

                if (!string.IsNullOrWhiteSpace(info.RegKey))
                {
                    if (NkxRegistryKeys.TryGet(info.RegKey, out var byReg) && byReg != null)
                        TryAdd($"HKLM(RegKey):{byReg.RegKey}", byReg.JdxHex, byReg.HuHex);
                    if (nkDb.TryGetKey(info.RegKey, out var nkReg) && nkReg != null)
                        TryAdd($"nklibs(RegKey):{nkReg.RegKey}", nkReg.JdxHex, nkReg.HuHex);
                }

                if (!string.IsNullOrWhiteSpace(info.Snpid))
                {
                    if (NkxRegistryKeys.TryGet(info.Snpid, out var bySnpid) && bySnpid != null)
                        TryAdd($"HKLM(SNPID):{bySnpid.RegKey}", bySnpid.JdxHex, bySnpid.HuHex);
                    if (nkDb.TryGetKey(info.Snpid, out var nkSnpid) && nkSnpid != null)
                        TryAdd($"nklibs(SNPID):{nkSnpid.RegKey}", nkSnpid.JdxHex, nkSnpid.HuHex);
                }

                string nicntName = Path.GetFileNameWithoutExtension(nicnt);
                if (NkxRegistryKeys.TryGet(nicntName, out var byName) && byName != null)
                    TryAdd($"HKLM(Name):{byName.RegKey}", byName.JdxHex, byName.HuHex);
                if (nkDb.TryGetKey(nicntName, out var nkName) && nkName != null)
                    TryAdd($"nklibs(Name):{nkName.RegKey}", nkName.JdxHex, nkName.HuHex);
            }

            string folderName = Path.GetFileName(cur);
            if (!string.IsNullOrWhiteSpace(folderName))
            {
                folderNames.Add(folderName);
                if (NkxRegistryKeys.TryGet(folderName, out var byFolder) && byFolder != null)
                    TryAdd($"HKLM(Folder):{byFolder.RegKey}", byFolder.JdxHex, byFolder.HuHex);
                if (nkDb.TryGetKey(folderName, out var nkFolder) && nkFolder != null)
                    TryAdd($"nklibs(Folder):{nkFolder.RegKey}", nkFolder.JdxHex, nkFolder.HuHex);
            }

            cur = Path.GetDirectoryName(cur);
        }

        // 3. Fuzzy nklibs.db fallback
        if (folderNames.Count > 0 && nkDb.Count > 0)
        {
            foreach (var match in nkDb.FindSimilarKeys(folderNames).Take(6))
                TryAdd($"nklibs(Similar):{match.RegKey}", match.JdxHex, match.HuHex);
        }

        return results;
    }

    private sealed record NicntKeyInfo(string? JdxHex, string? HuHex, string? Snpid, string? RegKey);

    private static NicntKeyInfo? TryReadNicnt(string nicntPath)
    {
        try
        {
            using var fs = new FileStream(nicntPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            int len = (int)Math.Min(NicntScanBytes, fs.Length);
            var buf = new byte[len];
            int read = fs.Read(buf, 0, len);
            string text = System.Text.Encoding.UTF8.GetString(buf, 0, read);

            var jdx = JdxRegex.Match(text);
            var hu = HuRegex.Match(text);
            var snpid = SnpidRegex.Match(text);
            var regKey = RegKeyRegex.Match(text);

            return new NicntKeyInfo(
                jdx.Success ? jdx.Groups[1].Value : null,
                hu.Success ? hu.Groups[1].Value : null,
                snpid.Success ? snpid.Groups[1].Value : null,
                regKey.Success ? regKey.Groups[1].Value : null);
        }
        catch
        {
            return null;
        }
    }
}
