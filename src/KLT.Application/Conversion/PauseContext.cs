namespace KLT.Application.Conversion;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

public enum PauseAction
{
    Proceed,
    Cancel
}

public sealed class PauseResult
{
    public PauseAction Action { get; init; } = PauseAction.Proceed;

    /// <summary>
    /// Confirmed comma-separated strip patterns (e.g. "*Surround*, *Mic3*") to apply to entries.
    /// </summary>
    public string? ConfirmedStripPatterns { get; init; }

    /// <summary>
    /// When true, automatically applies the confirmed patterns to all remaining monolith archives
    /// without re-prompting the user interactively on subsequent archives.
    /// </summary>
    public bool ApplyToAllRemainingMonoliths { get; init; }

    public static PauseResult Proceed(string? patterns = null, bool applyToAll = false) => new()
    {
        Action = PauseAction.Proceed,
        ConfirmedStripPatterns = patterns,
        ApplyToAllRemainingMonoliths = applyToAll
    };

    public static PauseResult Cancel() => new() { Action = PauseAction.Cancel };
}

public sealed class PauseSampleEntry
{
    public required string RelativePath { get; init; }
    public long SizeBytes { get; init; }
    public string SourceContainer { get; init; } = string.Empty;

    public string FileName => Path.GetFileName(RelativePath);

    public string FolderPath
    {
        get
        {
            string normalized = RelativePath.Replace('/', '\\');
            int idx = normalized.LastIndexOf('\\');
            return idx > 0 ? normalized[..idx] : string.Empty;
        }
    }
}

public sealed class PauseContext
{
    public required string LibraryName { get; init; }
    public string? StagingDirectory { get; init; }
    public required int TotalUnpackedFiles { get; init; }

    public int RemainingAudioCount { get; private set; }
    public IReadOnlyList<string> CurrentAudioFiles { get; private set; } = Array.Empty<string>();
    public IReadOnlyList<PauseSampleEntry> SampleEntries { get; private set; } = Array.Empty<PauseSampleEntry>();

    private readonly HashSet<string> _deletedOrStripped = new(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyCollection<string> DeletedOrStrippedEntries => _deletedOrStripped;

    [System.Diagnostics.CodeAnalysis.SetsRequiredMembers]
    public PauseContext(string libraryName, string stagingDirectory, int totalUnpackedFiles)
    {
        LibraryName = libraryName;
        StagingDirectory = stagingDirectory;
        TotalUnpackedFiles = totalUnpackedFiles;
        RefreshCurrentAudioFiles();
    }

    [System.Diagnostics.CodeAnalysis.SetsRequiredMembers]
    public PauseContext(string libraryName, IReadOnlyList<string> audioEntryPaths, int totalFiles, string? stagingDirectory = null)
    {
        LibraryName = libraryName;
        StagingDirectory = stagingDirectory;
        TotalUnpackedFiles = totalFiles;
        CurrentAudioFiles = audioEntryPaths;
        SampleEntries = audioEntryPaths
            .Select(p => new PauseSampleEntry { RelativePath = p })
            .ToList();
        RemainingAudioCount = audioEntryPaths.Count;
    }

    [System.Diagnostics.CodeAnalysis.SetsRequiredMembers]
    public PauseContext(string libraryName, IReadOnlyList<PauseSampleEntry> sampleEntries, int totalFiles, string? stagingDirectory = null)
    {
        LibraryName = libraryName;
        StagingDirectory = stagingDirectory;
        TotalUnpackedFiles = totalFiles;
        SampleEntries = sampleEntries;
        CurrentAudioFiles = sampleEntries.Select(e => e.RelativePath).ToList();
        RemainingAudioCount = sampleEntries.Count;
    }

    public void RefreshCurrentAudioFiles()
    {
        if (!string.IsNullOrEmpty(StagingDirectory) && Directory.Exists(StagingDirectory))
        {
            var files = Directory.GetFiles(StagingDirectory, "*.*", SearchOption.AllDirectories)
                .Where(f => f.EndsWith(".ncw", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
                .ToList();
            CurrentAudioFiles = files;
            SampleEntries = files
                .Select(f => new PauseSampleEntry
                {
                    RelativePath = Path.GetRelativePath(StagingDirectory, f),
                    SizeBytes = new FileInfo(f).Length
                })
                .ToList();
            RemainingAudioCount = CurrentAudioFiles.Count;
        }
        else if (CurrentAudioFiles.Count == 0)
        {
            SampleEntries = Array.Empty<PauseSampleEntry>();
            RemainingAudioCount = 0;
        }
    }

    public static List<Regex> CompileRegexes(IEnumerable<string> rawPatterns)
    {
        var regexes = new List<Regex>();
        foreach (var raw in rawPatterns)
        {
            var p = raw.Trim();
            if (string.IsNullOrWhiteSpace(p)) continue;

            if (!p.Contains('*') && !p.Contains('?'))
            {
                p = $"*{p}*";
            }

            string regexPattern = "^" + Regex.Escape(p)
                .Replace(@"\*", ".*")
                .Replace(@"\?", ".") + "$";

            regexes.Add(new Regex(regexPattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
        }
        return regexes;
    }

    /// <summary>
    /// Returns audio samples matching the provided patterns without deleting them.
    /// Supports both staged disk files and in-memory archive entry catalogs.
    /// </summary>
    public IReadOnlyList<string> GetMatchingFiles(IEnumerable<string> rawPatterns)
    {
        var regexes = CompileRegexes(rawPatterns);
        if (regexes.Count == 0) return Array.Empty<string>();

        var matches = new List<string>();
        foreach (var file in CurrentAudioFiles)
        {
            string fileName = Path.GetFileName(file);
            string relPath = !string.IsNullOrEmpty(StagingDirectory) && Directory.Exists(StagingDirectory)
                ? Path.GetRelativePath(StagingDirectory, file)
                : file;

            if (regexes.Any(r => r.IsMatch(fileName) || r.IsMatch(relPath)))
            {
                matches.Add(file);
            }
        }
        return matches;
    }

    /// <summary>
    /// Excludes or deletes audio samples matching the provided patterns (e.g. "Surround", "*Mic3*").
    /// If files exist on disk in StagingDirectory, deletes them. Also tracks excluded entries in memory.
    /// </summary>
    public int DeleteMatchingFiles(IEnumerable<string> rawPatterns)
    {
        var regexes = CompileRegexes(rawPatterns);
        if (regexes.Count == 0) return 0;

        int deleted = 0;
        var toRemove = new List<string>();

        foreach (var file in CurrentAudioFiles)
        {
            string fileName = Path.GetFileName(file);
            string relPath = !string.IsNullOrEmpty(StagingDirectory) && Directory.Exists(StagingDirectory)
                ? Path.GetRelativePath(StagingDirectory, file)
                : file;

            bool matches = regexes.Any(r => r.IsMatch(fileName) || r.IsMatch(relPath));
            if (matches)
            {
                toRemove.Add(file);
                if (!string.IsNullOrEmpty(StagingDirectory) && File.Exists(file))
                {
                    try
                    {
                        File.Delete(file);
                    }
                    catch { }
                }
                deleted++;
            }
        }

        if (toRemove.Count > 0)
        {
            var removedSet = toRemove.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var updated = CurrentAudioFiles.Except(toRemove, StringComparer.OrdinalIgnoreCase).ToList();
            CurrentAudioFiles = updated;
            SampleEntries = SampleEntries
                .Where(e => !removedSet.Contains(e.RelativePath) &&
                            (string.IsNullOrEmpty(StagingDirectory) ||
                             !removedSet.Contains(Path.Combine(StagingDirectory, e.RelativePath))))
                .ToList();
            RemainingAudioCount = updated.Count;
            foreach (var r in toRemove)
            {
                _deletedOrStripped.Add(r);
            }
        }

        return deleted;
    }
}
