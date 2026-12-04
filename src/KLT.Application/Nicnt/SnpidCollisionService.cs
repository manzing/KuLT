namespace KLT.Application.Nicnt;

using System;
using System.Collections.Generic;
using System.IO;
using System.Xml;
using Microsoft.Win32;
using NKXTool.Core.Cryptography;

/// <summary>
/// Service providing comprehensive anti-collision checking and generation for Kontakt SNPIDs and Registry Keys.
/// Aggregates known identifiers from:
/// 1. Windows Registry (HKLM\SOFTWARE\Native Instruments and WOW6432Node)
/// 2. Official Native Instruments product database (NativeAccess.xml)
/// 3. Offline nklibs.db key database
/// </summary>
public sealed class SnpidCollisionService
{
    private static readonly Lazy<SnpidCollisionService> _instance = new(() => new SnpidCollisionService());
    public static SnpidCollisionService Instance => _instance.Value;

    private readonly Dictionary<string, string> _snpids = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _regKeys = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _reservedSnpids = new(StringComparer.OrdinalIgnoreCase);
    private readonly Random _rng = new();
    private readonly object _lock = new();

    public int TotalKnownSnpids
    {
        get { lock (_lock) { return _snpids.Count; } }
    }

    public int TotalKnownRegKeys
    {
        get { lock (_lock) { return _regKeys.Count; } }
    }

    public SnpidCollisionService()
    {
        Initialize();
    }

    private void Initialize()
    {
        // 1. Scan official NativeAccess.xml if present on the system
        try
        {
            string naXml = NkxKeyDatabase.ResolveDefaultNativeAccessXmlPath();
            if (File.Exists(naXml))
            {
                ScanNativeAccessXml(naXml);
            }
        }
        catch { }

        // 2. Scan Windows Registry for installed/registered libraries
        try
        {
            ScanRegistry();
        }
        catch { }

        // 3. Scan nklibs.db if present
        try
        {
            string dbPath = NkxKeyDatabase.ResolveDefaultDbPath();
            if (File.Exists(dbPath))
            {
                ScanDbFile(dbPath);
            }
        }
        catch { }
    }

    private void ScanNativeAccessXml(string xmlPath)
    {
        using var stream = File.OpenRead(xmlPath);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            IgnoreWhitespace = true,
            DtdProcessing = DtdProcessing.Ignore
        });

        string? currentName = null;
        string? currentSnpid = null;
        string? currentRegKey = null;
        string? currentTag = null;

        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.Element)
            {
                currentTag = reader.Name;
                if (currentTag == "Product")
                {
                    currentName = null;
                    currentSnpid = null;
                    currentRegKey = null;
                }
            }
            else if (reader.NodeType == XmlNodeType.Text)
            {
                if (currentTag == "Name")
                {
                    currentName = reader.Value.Trim();
                }
                else if (currentTag == "SNPID")
                {
                    currentSnpid = reader.Value.Trim().ToUpperInvariant();
                }
                else if (currentTag == "RegKey")
                {
                    currentRegKey = reader.Value.Trim();
                }
            }
            else if (reader.NodeType == XmlNodeType.EndElement)
            {
                if (reader.Name == "Product")
                {
                    string title = !string.IsNullOrWhiteSpace(currentName) ? currentName : (currentRegKey ?? "Unknown Library");
                    lock (_lock)
                    {
                        if (!string.IsNullOrWhiteSpace(currentSnpid))
                        {
                            _snpids.TryAdd(currentSnpid, title);
                        }
                        if (!string.IsNullOrWhiteSpace(currentRegKey))
                        {
                            _regKeys.TryAdd(currentRegKey, title);
                        }
                    }
                }
                currentTag = null;
            }
        }
    }

    private void ScanRegistry()
    {
        if (!OperatingSystem.IsWindows()) return;

        string[] registryRoots = [
            @"SOFTWARE\Native Instruments",
            @"SOFTWARE\WOW6432Node\Native Instruments"
        ];

        foreach (var rootPath in registryRoots)
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(rootPath);
                if (key == null) continue;

                foreach (string subKeyName in key.GetSubKeyNames())
                {
                    lock (_lock)
                    {
                        _regKeys.TryAdd(subKeyName, subKeyName);
                    }

                    try
                    {
                        using var sub = key.OpenSubKey(subKeyName);
                        if (sub != null)
                        {
                            string? snpid = sub.GetValue("SNPID")?.ToString()?.Trim().ToUpperInvariant();
                            string? regKey = sub.GetValue("RegKey")?.ToString()?.Trim();
                            string? name = sub.GetValue("Name")?.ToString()?.Trim();
                            string effectiveName = !string.IsNullOrWhiteSpace(name) ? name : subKeyName;

                            lock (_lock)
                            {
                                if (!string.IsNullOrWhiteSpace(snpid))
                                {
                                    _snpids.TryAdd(snpid, effectiveName);
                                }
                                if (!string.IsNullOrWhiteSpace(regKey))
                                {
                                    _regKeys.TryAdd(regKey, effectiveName);
                                }
                            }
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }
    }

    private void ScanDbFile(string dbPath)
    {
        foreach (var line in File.ReadLines(dbPath))
        {
            string trimmed = line.Trim();
            if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
            {
                string snpid = trimmed[1..^1].Trim().ToUpperInvariant();
                if (!string.IsNullOrWhiteSpace(snpid))
                {
                    lock (_lock)
                    {
                        _snpids.TryAdd(snpid, $"nklibs.db entry [{snpid}]");
                    }
                }
            }
        }
    }

    /// <summary>
    /// Checks whether the specified SNPID is already registered or assigned to an existing library.
    /// </summary>
    public bool IsSnpidTaken(string? snpid, out string? conflictingLibrary)
    {
        conflictingLibrary = null;
        if (string.IsNullOrWhiteSpace(snpid)) return false;

        string clean = snpid.Trim().ToUpperInvariant();
        lock (_lock)
        {
            return _snpids.TryGetValue(clean, out conflictingLibrary);
        }
    }

    /// <summary>
    /// Checks whether the specified Registry Key is already in use by an existing library.
    /// </summary>
    public bool IsRegKeyTaken(string? regKey, out string? conflictingLibrary)
    {
        conflictingLibrary = null;
        if (string.IsNullOrWhiteSpace(regKey)) return false;

        string clean = regKey.Trim();
        lock (_lock)
        {
            return _regKeys.TryGetValue(clean, out conflictingLibrary);
        }
    }

    /// <summary>
    /// Generates a guaranteed non-colliding random SNPID.
    /// Uses 'U' prefix (standard unofficial/user Kontakt library convention) and ensures the code is free.
    /// </summary>
    public string GenerateAvailableSnpid(string prefix = "U")
    {
        lock (_lock)
        {
            // A code handed out once must not be handed out again in this session: without this
            // reservation two generated libraries could receive the same SNPID.
            bool IsFree(string candidate) =>
                !_snpids.ContainsKey(candidate) && !_reservedSnpids.Contains(candidate);

            string Reserve(string candidate)
            {
                _reservedSnpids.Add(candidate);
                return candidate;
            }

            // 1. Try random hex candidates in U01..UFF first (standard User range)
            for (int attempt = 0; attempt < 500; attempt++)
            {
                int val = _rng.Next(0x01, 0xFF);
                string candidate = $"{prefix}{val:X2}";
                if (IsFree(candidate))
                {
                    return Reserve(candidate);
                }
            }

            // 2. If standard hex range is saturated or colliding, try alphanumeric U00..UZZ
            const string chars = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";
            for (int attempt = 0; attempt < 1000; attempt++)
            {
                char c1 = chars[_rng.Next(chars.Length)];
                char c2 = chars[_rng.Next(chars.Length)];
                string candidate = $"{prefix}{c1}{c2}";
                if (IsFree(candidate))
                {
                    return Reserve(candidate);
                }
            }

            // 3. Fallback to other user prefixes if U is fully saturated
            string[] fallbackPrefixes = ["V", "W", "X", "Y", "Z"];
            foreach (var pfx in fallbackPrefixes)
            {
                for (int i = 1; i <= 0xFF; i++)
                {
                    string candidate = $"{pfx}{i:X2}";
                    if (IsFree(candidate))
                    {
                        return Reserve(candidate);
                    }
                }
            }

            // 4. Last resort: scan the requested prefix itself instead of returning a code that
            // may already be taken.
            for (int i = 0; i <= 0xFF; i++)
            {
                string candidate = $"{prefix}{i:X2}";
                if (IsFree(candidate))
                {
                    return Reserve(candidate);
                }
            }

            throw new InvalidOperationException(
                $"No free SNPID left for prefix '{prefix}'. Choose another prefix or remove an unused library.");
        }
    }
}
